package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"
)

type issueResp struct {
	Data struct {
		IlisParcelID         string        `json:"ilis_parcel_id"`
		Certificate          Certificate   `json:"certificate"`
		PreviousCertificates []Certificate `json:"previous_certificates"`
		SourceUpdatedAt      string        `json:"source_updated_at"`
		Webhook              string        `json:"webhook"`
	} `json:"data"`
}

func decodeIssue(t *testing.T, b []byte) issueResp {
	t.Helper()
	var r issueResp
	if err := json.Unmarshal(b, &r); err != nil {
		t.Fatalf("giải mã: %v; %s", err, b)
	}
	return r
}

func TestDevSeedMirrorParcels(t *testing.T) {
	ts := newTestServer(t, nil)
	certs := map[string]string{"2": "CT-015842", "3": "CT-015843", "4": "CT-015844", "5": "CT-015845", "6": "CT-015846", "7": "CT-015847"}
	for _, no := range []string{"2", "3", "4", "5", "6", "7"} {
		resp, b := do(t, ts, "GET", "/ilis/v1/parcels/by-location?admin_unit_code=GL00001&map_sheet_no=901&parcel_no="+no, nil, "")
		if resp.StatusCode != 200 {
			t.Fatalf("thửa dev seed %s: %d %s", no, resp.StatusCode, b)
		}
		p := decodeParcel(t, b)
		if p.Certificate == nil || p.Certificate.CertificateNo != certs[no] || p.AreaM2 != 100 || !p.Simulated {
			t.Fatalf("thửa dev seed %s sai: %+v", no, p)
		}
		if p.SourceUpdatedAt.Location() != time.UTC {
			t.Fatalf("source_updated_at của thửa dev seed %s phải là UTC: %v", no, p.SourceUpdatedAt)
		}
		if len(p.LandUsers) != 1 || p.LandUsers[0].NationalID != "999000000001" {
			t.Fatalf("chủ sử dụng dev seed %s sai: %+v", no, p.LandUsers)
		}
	}
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/by-location?admin_unit_code=GL00001&map_sheet_no=901&parcel_no=1", nil, "")
	if resp.StatusCode != 404 {
		t.Fatalf("GL-000001 (hồ sơ giả lập đang xử lý) không có trên iLIS giả lập, được %d", resp.StatusCode)
	}
}

func TestIssueCertificateReplacesOld(t *testing.T) {
	var mu sync.Mutex
	var hooks []map[string]any
	var auth string
	sink := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var m map[string]any
		_ = json.NewDecoder(r.Body).Decode(&m)
		mu.Lock()
		hooks = append(hooks, m)
		auth = r.Header.Get("Authorization")
		mu.Unlock()
		w.WriteHeader(http.StatusCreated)
	}))
	t.Cleanup(sink.Close)
	ts := newTestServer(t, func(c *Config) { c.WebhookURL = sink.URL; c.WebhookToken = "wh-token" })

	body := `{"admin_unit_code":"GL00001","map_sheet_no":"901","parcel_no":"3"}`
	resp, b := do(t, ts, "POST", "/mock/certificates", nil, body)
	if resp.StatusCode != 201 {
		t.Fatalf("cấp Giấy chứng nhận: %d %s", resp.StatusCode, b)
	}
	r := decodeIssue(t, b)
	if r.Data.Certificate.CertificateNo != "GL 100001" || r.Data.Certificate.Status != "issued" ||
		r.Data.Certificate.TermType != "fixed_term" || r.Data.Certificate.TermEndDate == nil {
		t.Fatalf("giấy mới sai: %+v", r.Data.Certificate)
	}
	if len(r.Data.PreviousCertificates) != 1 || r.Data.PreviousCertificates[0].CertificateNo != "CT-015843" ||
		r.Data.PreviousCertificates[0].Status != "replaced" {
		t.Fatalf("giấy cũ phải replaced: %+v", r.Data.PreviousCertificates)
	}
	if !strings.HasSuffix(r.Data.SourceUpdatedAt, "Z") {
		t.Fatalf("source_updated_at phải là mốc UTC: %s", r.Data.SourceUpdatedAt)
	}
	if r.Data.Webhook != "sent" {
		t.Fatalf("thông báo biến động: %s", r.Data.Webhook)
	}
	mu.Lock()
	if len(hooks) != 1 || hooks[0]["ilis_parcel_id"] != "ILIS-GL-DEV-000003" || hooks[0]["webhook_ref"] == "" || auth != "Bearer wh-token" {
		t.Fatalf("webhook sai: %v %q", hooks, auth)
	}
	mu.Unlock()

	// Bản ghi thửa trả giấy mới; giấy cũ vẫn tra được với status replaced (sàn không sinh e_cert_not_found).
	_, b = do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-DEV-000003", nil, "")
	if p := decodeParcel(t, b); p.Certificate.CertificateNo != "GL 100001" {
		t.Fatalf("thửa chưa đổi giấy: %+v", p.Certificate)
	}
	resp, b = do(t, ts, "GET", "/ilis/v1/certificates/CT-015843", nil, "")
	var rec struct {
		Certificate  Certificate `json:"certificate"`
		IlisParcelID string      `json:"ilis_parcel_id"`
	}
	_ = json.Unmarshal(b, &rec)
	if resp.StatusCode != 200 || rec.Certificate.Status != "replaced" || rec.IlisParcelID != "ILIS-GL-DEV-000003" {
		t.Fatalf("tra giấy cũ: %d %s", resp.StatusCode, b)
	}

	// ilis_delta từ mốc lớn nhất của bộ dữ liệu gốc đọc được thửa vừa biến động.
	_, b = do(t, ts, "GET", "/ilis/v1/parcels/changes?since=2026-12-06T08:00:00%2B07:00", nil, "")
	var pg page
	_ = json.Unmarshal(b, &pg)
	if len(pg.Items) != 1 || pg.Items[0].IlisParcelID != "ILIS-GL-DEV-000003" {
		t.Fatalf("ilis_delta phải trả đúng thửa vừa biến động: %s", b)
	}

	// Gọi lại cùng số: không cấp lần hai.
	resp, b = do(t, ts, "POST", "/mock/certificates", nil, `{"ilis_parcel_id":"ILIS-GL-DEV-000003","certificate_no":"GL 100001"}`)
	if resp.StatusCode != 200 || decodeIssue(t, b).Data.Webhook != "not_sent" {
		t.Fatalf("gọi lại phải 200 không gửi thông báo: %d %s", resp.StatusCode, b)
	}
	// Số đã dùng cho thửa khác (kể cả giấy đã thay).
	resp, _ = do(t, ts, "POST", "/mock/certificates", nil, `{"ilis_parcel_id":"ILIS-GL-DEV-000004","certificate_no":"CT-015843"}`)
	if resp.StatusCode != 409 {
		t.Fatalf("số trùng phải 409, được %d", resp.StatusCode)
	}

	// DELETE /mock/state trả về bộ dữ liệu gốc.
	resp, _ = do(t, ts, "DELETE", "/mock/state", nil, "")
	if resp.StatusCode != 204 {
		t.Fatalf("xoá trạng thái: %d", resp.StatusCode)
	}
	_, b = do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-DEV-000003", nil, "")
	if p := decodeParcel(t, b); p.Certificate.CertificateNo != "CT-015843" || len(p.PreviousCertificates) != 0 {
		t.Fatalf("chưa về dữ liệu gốc: %+v", p)
	}
}

func TestIssueCertificateValidation(t *testing.T) {
	ts := newTestServer(t, nil)
	cases := []struct {
		body   string
		status int
	}{
		{`{}`, 400},
		{`{"x":1}`, 400},
		{`{"admin_unit_code":"GL00001","map_sheet_no":"901"}`, 400},
		{`{"ilis_parcel_id":"ILIS-GL-DEV-000002","parcel_no":"2"}`, 400},
		{`{"ilis_parcel_id":"ILIS-GL-DEV-000002","issued_date":"14/12/2026"}`, 400},
		{`{"ilis_parcel_id":"ILIS-GL-DEV-000002","land_users":[{"owner_kind":"x","full_name":"A","national_id":"1"}]}`, 400},
		{`{"ilis_parcel_id":"KHONG-CO"}`, 404},
		{`{"admin_unit_code":"GL00001","map_sheet_no":"901","parcel_no":"99"}`, 404},
	}
	for _, c := range cases {
		resp, b := do(t, ts, "POST", "/mock/certificates", nil, c.body)
		if resp.StatusCode != c.status {
			t.Errorf("%s: được %d, cần %d (%s)", c.body, resp.StatusCode, c.status, b)
		}
	}
	// Webhook không cấu hình: vẫn cấp, báo disabled; chủ sử dụng mới thay chủ cũ.
	resp, b := do(t, ts, "POST", "/mock/certificates", nil, `{"ilis_parcel_id":"ILIS-GL-DEV-000002","issued_date":"2026-12-14",`+
		`"land_users":[{"owner_kind":"citizen","full_name":"Trần Thị Hương","national_id":"999000000002","national_id_masked":"9990•••••002","is_primary":true}]}`)
	if resp.StatusCode != 201 || decodeIssue(t, b).Data.Webhook != "disabled" {
		t.Fatalf("cấp không webhook: %d %s", resp.StatusCode, b)
	}
	_, b = do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-DEV-000002", nil, "")
	p := decodeParcel(t, b)
	if len(p.LandUsers) != 1 || p.LandUsers[0].NationalID != "999000000002" || *p.Certificate.IssuedDate != "2026-12-14" {
		t.Fatalf("chủ sử dụng, ngày cấp sai: %+v %+v", p.LandUsers, p.Certificate)
	}
}

func TestRegistrationIssuesCertificate(t *testing.T) {
	ts := newTestServer(t, nil)
	body := `{"ilis_parcel_id":"ILIS-GL-DEV-000004","case_code":"CT-GL-901-005","new_certificate_no":"GL 200004","registered_at":"2026-12-14T09:00:00+07:00"}`
	for i, want := range []int{202, 202} { // gọi lại cùng số: vẫn 202, không cấp lần hai
		resp, b := do(t, ts, "POST", "/ilis/v1/registrations", nil, body)
		if resp.StatusCode != want {
			t.Fatalf("lần %d: %d %s", i, resp.StatusCode, b)
		}
	}
	_, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-DEV-000004", nil, "")
	p := decodeParcel(t, b)
	if p.Certificate.CertificateNo != "GL 200004" || len(p.PreviousCertificates) != 1 {
		t.Fatalf("ghi trả phải cấp giấy mới đúng một lần: %+v %+v", p.Certificate, p.PreviousCertificates)
	}
}

func TestIssueCertificateConcurrent(t *testing.T) {
	store, err := LoadStore(true)
	if err != nil {
		t.Fatal(err)
	}
	srv := NewServer(Config{DefaultScenario: ScenarioNormal}, store, slog.New(slog.NewTextHandler(io.Discard, nil)))
	ts := httptest.NewServer(srv.Handler())
	t.Cleanup(ts.Close)
	var wg sync.WaitGroup
	for i := 0; i < 8; i++ {
		wg.Add(2)
		go func() {
			defer wg.Done()
			_, _ = store.IssueCertificate(IssueInput{IlisParcelID: "ILIS-GL-DEV-000005"}, time.Now())
		}()
		go func() {
			defer wg.Done()
			do(t, ts, "GET", "/ilis/v1/parcels?page_size=500", nil, "")
		}()
	}
	wg.Wait()
	p, _ := store.Get("ILIS-GL-DEV-000005")
	if len(p.PreviousCertificates) != 8 {
		t.Fatalf("cần 8 giấy đã thay, được %d", len(p.PreviousCertificates))
	}
	seen := map[string]bool{p.Certificate.CertificateNo: true}
	for _, c := range p.PreviousCertificates {
		if seen[c.CertificateNo] {
			t.Fatalf("số Giấy chứng nhận trùng: %s", c.CertificateNo)
		}
		seen[c.CertificateNo] = true
	}
}

func TestDevSeedParcelsOnlyWhenEnabled(t *testing.T) {
	without, err := LoadStore(false)
	if err != nil {
		t.Fatal(err)
	}
	with, err := LoadStore(true)
	if err != nil {
		t.Fatal(err)
	}
	countDev := func(s *Store) int {
		n := 0
		for _, p := range s.parcels {
			if strings.HasPrefix(p.IlisParcelID, "ILIS-GL-DEV-") {
				n++
			}
		}
		return n
	}
	if countDev(without) != 0 {
		t.Fatalf("không bật dev seed mà có %d thửa ILIS-GL-DEV-*", countDev(without))
	}
	if countDev(with) == 0 || len(with.parcels) != len(without.parcels)+countDev(with) {
		t.Fatalf("bật dev seed phải thêm đúng các thửa ILIS-GL-DEV-*: %d so với %d", len(with.parcels), len(without.parcels))
	}
	if err := without.Reset(); err != nil || countDev(without) != 0 {
		t.Fatalf("Reset phải giữ lựa chọn dev seed: err=%v dev=%d", err, countDev(without))
	}
}
