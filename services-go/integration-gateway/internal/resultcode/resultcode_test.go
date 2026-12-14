package resultcode

import "testing"

func TestValid(t *testing.T) {
	for _, c := range []string{OK, NotFound, SchemaError, Timeout, NetworkError, CircuitOpen, Duplicate, SignatureInvalid,
		"http_100", "http_404", "http_503", "http_599"} {
		if !Valid(c) {
			t.Errorf("%q phải thuộc danh mục", c)
		}
	}
	for _, c := range []string{"", "OK", "http_600", "http_99", "http_5031", "http_", "rejected", "manual_review", " ok", "ok\n"} {
		if Valid(c) {
			t.Errorf("%q không được thuộc danh mục", c)
		}
	}
}

func TestHTTP(t *testing.T) {
	cases := map[int]string{200: "http_200", 409: "http_409", 503: "http_503", 0: NetworkError, 99: NetworkError, 600: NetworkError}
	for in, want := range cases {
		if got := HTTP(in); got != want || !Valid(got) {
			t.Errorf("HTTP(%d) = %q, muốn %q", in, got, want)
		}
	}
}
