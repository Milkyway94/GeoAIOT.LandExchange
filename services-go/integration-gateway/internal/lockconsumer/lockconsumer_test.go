package lockconsumer

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"testing"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

type fakeStore struct {
	calls []string
	err   error
}

func (f *fakeStore) MarkParcelLocked(_ context.Context, errID, parcelID string) (bool, error) {
	f.calls = append(f.calls, errID+"|"+parcelID)
	return f.err == nil, f.err
}

const (
	errID    = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"
	parcelID = "0193b8a4-7c1e-7d2a-9f3b-0000000000p1"
	parcelOK = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
)

func env(name string, version int, payload any) kafka.Envelope {
	raw, _ := json.Marshal(payload)
	return kafka.Envelope{EventName: name, EventVersion: version, Payload: raw}
}

func h(st Store) *Handler {
	return &Handler{Store: st, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
}

func TestHandleMarksLocked(t *testing.T) {
	st := &fakeStore{}
	err := h(st).Handle(context.Background(), env(EventName, 1,
		map[string]any{"parcel_id": parcelOK, "sync_status": "mismatched_owner", "sync_error_id": errID, "them": 1}))
	if err != nil || len(st.calls) != 1 || st.calls[0] != errID+"|"+parcelOK {
		t.Fatal(err, st.calls)
	}
	if Topic != "gddd.domain.parcel" {
		t.Fatal(Topic)
	}
}

func TestHandleIgnoresOtherEvents(t *testing.T) {
	st := &fakeStore{}
	if err := h(st).Handle(context.Background(), env("parcel.unlocked", 1, map[string]any{})); err != nil || len(st.calls) != 0 {
		t.Fatal(err, st.calls)
	}
}

func TestHandleErrors(t *testing.T) {
	cases := []struct {
		name      string
		e         kafka.Envelope
		storeErr  error
		permanent bool
	}{
		{"sai phiên bản", env(EventName, 2, map[string]any{}), nil, true},
		{"payload không phải đối tượng", kafka.Envelope{EventName: EventName, EventVersion: 1, Payload: json.RawMessage(`[1]`)}, nil, true},
		{"thiếu uuid", env(EventName, 1, map[string]any{"parcel_id": parcelID, "sync_error_id": errID}), nil, true},
		{"không có bản ghi", env(EventName, 1, map[string]any{"parcel_id": parcelOK, "sync_error_id": errID}), store.ErrSyncErrorNotFound, true},
		{"lỗi CSDL thử lại", env(EventName, 1, map[string]any{"parcel_id": parcelOK, "sync_error_id": errID}), errors.New("db"), false},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			err := h(&fakeStore{err: tc.storeErr}).Handle(context.Background(), tc.e)
			if err == nil || retry.IsPermanent(err) != tc.permanent {
				t.Fatalf("%v permanent=%v", err, retry.IsPermanent(err))
			}
		})
	}
}
