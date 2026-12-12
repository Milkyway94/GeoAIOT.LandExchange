package syncer

import (
	"context"
	"encoding/hex"
	"encoding/json"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

// snapshotSchema là chính tệp schema hợp đồng của sự kiện.
var snapshotSchema = filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas",
	"ilis.parcel_snapshot_synced.v1.schema.json")

func validateSnapshot(t *testing.T, ev events.Outbox) {
	t.Helper()
	path, err := filepath.Abs(snapshotSchema)
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	sch, err := c.Compile(path)
	if err != nil {
		t.Fatalf("biên dịch schema: %v", err)
	}
	raw, err := json.Marshal(outbox.ToEnvelope(ev))
	if err != nil {
		t.Fatal(err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := sch.Validate(doc); err != nil {
		t.Fatalf("không khớp schema hợp đồng: %v\n%s", err, raw)
	}
}

func fullParcel() ilis.Parcel {
	return ilis.Parcel{IlisParcelID: "ILIS-GL-000004", MapSheetNo: "31", ParcelNo: "90", LegacyAdminUnitCode: "92L01",
		LegacyAddressText: "địa chỉ cũ", AreaCentiM2: 6430, LandTypeCode: "ODT", TermType: "fixed_term", TermEndDate: "2054-06-30",
		SourceUpdatedAt: time.Date(2026, 11, 20, 8, 0, 0, 123456789, time.FixedZone("ICT", 7*3600)),
		Certificate:     &ilis.Certificate{IlisCertificateID: "C-1", CertificateNo: "GL 000104", Status: "issued", IssuedDate: "2019-05-17"},
		LandUsers: []ilis.LandUser{
			{OwnerKind: "citizen", FullName: "Võ Văn Giàu", NationalID: "999000000006", NationalIDMasked: "999******006", ShareRatio: "0.5000"},
			{OwnerKind: "organization", FullName: "Công ty X", ShareRatio: "1"},
		},
		Restrictions: []ilis.Restriction{{DocumentNo: "KB-1", RestrictionType: "seizure", IssuingAuthority: "THA", EffectiveFrom: "2026-11-30"}}}
}

func TestSnapshotMatchesContractSchema(t *testing.T) {
	ctx := requestid.With(context.Background(), "req-1")
	at := time.Date(2026, 12, 10, 2, 0, 0, 0, time.UTC)
	cases := map[string]events.Snapshot{
		"đủ trường":    BuildSnapshot(fullParcel(), "92TA", events.NewID(), events.NewID(), pepper, at),
		"thửa chưa có": BuildSnapshot(ilis.Parcel{IlisParcelID: "X", MapSheetNo: "1", ParcelNo: "2", AreaCentiM2: 100, LandTypeCode: "ONT", TermType: "indefinite"}, "", "", "", pepper, at),
	}
	for name, s := range cases {
		t.Run(name, func(t *testing.T) {
			ev, err := events.NewIlisParcelSnapshotSynced(ctx, s, at)
			if err != nil {
				t.Fatal(err)
			}
			validateSnapshot(t, ev)
			if key, err := events.PartitionKey(ev.EventName, ev.AggregateID, ev.Payload); err != nil || key != s.IlisParcelID {
				t.Fatal(key, err)
			}
		})
	}
}

func TestSnapshotHasNoPlainPersonalData(t *testing.T) {
	s := BuildSnapshot(fullParcel(), "92TA", "", "", pepper, time.Now())
	raw, _ := json.Marshal(s)
	for _, plain := range []string{"999000000006", "Võ Văn", "Giàu", "999******006"} {
		if strings.Contains(string(raw), plain) {
			t.Fatalf("payload lộ %q: %s", plain, raw)
		}
	}
	u := s.LandUsers[0]
	if *u.OwnerRefHash != hex.EncodeToString(reconcile.HashNationalID("999000000006", pepper)) {
		t.Fatal("băm phải cùng cách với parcel_owner.national_id_hash")
	}
	if *u.OwnerRefMasked != "9990•••••006" || u.OwnerNameMasked != "V. V. G." {
		t.Fatal(*u.OwnerRefMasked, u.OwnerNameMasked)
	}
	if s.LandUsers[1].OwnerRefHash != nil || s.LandUsers[1].OwnerRefMasked != nil {
		t.Fatal("không có số thì băm và dạng che là null")
	}
	if *s.Parcel.AddressText != "địa chỉ cũ" || s.ParcelID != nil || s.SyncJobID != nil {
		t.Fatalf("%+v", s)
	}
}

func TestMaskRefShort(t *testing.T) {
	if MaskRef("12345") != "•••••" {
		t.Fatal(MaskRef("12345"))
	}
}
