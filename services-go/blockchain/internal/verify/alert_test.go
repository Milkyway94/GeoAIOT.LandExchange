package verify

import (
	"bytes"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"net"
	"path/filepath"
	"strings"
	"testing"

	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/services-go/blockchain/internal/outbox"
)

const testIPHashKey = "muoi-ip-chi-dung-cho-kiem-thu-01"

// Cảnh báo dò quét phát security.alert_raised v2: hợp lệ theo đúng tệp schema của hợp đồng,
// client_ip_hash = HMAC-SHA256(GDDD_IP_HASH_KEY, IP) hex, không có IP dạng rõ ở bất kỳ đâu.
func TestScanningAlertMatchesV2Schema(t *testing.T) {
	alerts := &sink{}
	h, _ := newHandler(alerts)
	for range 51 {
		serve(h, "/api/v1/verification-codes/"+goodCode)
	}
	if len(alerts.evs) != 1 {
		t.Fatalf("phải có đúng một cảnh báo, được %d", len(alerts.evs))
	}
	ev := alerts.evs[0]
	if ev.EventVersion != 2 {
		t.Fatalf("security.alert_raised phải là v2, được v%d", ev.EventVersion)
	}
	raw, err := json.Marshal(outbox.ToEnvelope(ev))
	if err != nil {
		t.Fatal(err)
	}
	if bytes.Contains(raw, []byte("203.0.113.7")) {
		t.Fatalf("IP dạng rõ không được có trong sự kiện: %s", raw)
	}
	schemaPath, err := filepath.Abs(filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas",
		"security.alert_raised.v2.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	schema, err := c.Compile(schemaPath)
	if err != nil {
		t.Fatalf("biên dịch schema: %v", err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := schema.Validate(doc); err != nil {
		t.Fatalf("sự kiện không khớp schema v2: %v\n%s", err, raw)
	}
	m := hmac.New(sha256.New, []byte(testIPHashKey))
	m.Write([]byte("203.0.113.7"))
	var payload struct {
		ClientIPHash string `json:"client_ip_hash"`
	}
	if err := json.Unmarshal(ev.Payload, &payload); err != nil {
		t.Fatal(err)
	}
	if payload.ClientIPHash != hex.EncodeToString(m.Sum(nil)) {
		t.Fatalf("client_ip_hash phải là HMAC-SHA256 hex của IP với GDDD_IP_HASH_KEY: %s", payload.ClientIPHash)
	}
}

func TestClientIPHashNormalizesMappedIPv4(t *testing.T) {
	key := []byte(testIPHashKey)
	a := ClientIPHash(key, net.ParseIP("::ffff:10.80.12.40"))
	b := ClientIPHash(key, net.ParseIP("10.80.12.40"))
	if a == nil || b == nil || *a != *b {
		t.Fatal("IPv4 ánh xạ trong IPv6 phải băm như IPv4")
	}
	if ClientIPHash(key, nil) != nil {
		t.Fatal("không có IP thì client_ip_hash null")
	}
}
