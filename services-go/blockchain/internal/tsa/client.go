// Package tsa là client cấp dấu thời gian theo RFC 3161 (docs/05 mục 5.17). Chỉ gửi mã băm, không
// bao giờ gửi dữ liệu. Môi trường phát triển và kiểm thử gọi giả lập infra/mocks/tsa; nhà cung cấp
// thật còn CẦN CHỐT (docs/05 mục 5.17).
//
// Phản hồi được kiểm đủ bốn điều của mục 5.17: status thành công, nonce khớp, mã băm trong token
// khớp mã băm đã gửi, chữ ký TSA hợp lệ và chứng thư TSA chuỗi về gốc tin cậy, còn hiệu lực tại
// thời điểm trong token, có mục đích TimeStamping.
package tsa

import (
	"bytes"
	"context"
	"crypto"
	"crypto/rand"
	"crypto/x509"
	"encoding/pem"
	"errors"
	"fmt"
	"io"
	"math/big"
	"net/http"
	"os"
	"sync"
	"time"

	"github.com/digitorus/pkcs7"
	"github.com/digitorus/timestamp"
)

// parseMu tuần tự hoá mọi lời gọi phân tích của digitorus/pkcs7 và digitorus/timestamp: thư viện
// ghi một biến toàn cục (encodeIndent trong ber.go) khi chuyển BER sang DER, đua dữ liệu khi gọi
// song song (go test -race phát hiện).
var parseMu sync.Mutex

func parseResponse(body []byte) (*timestamp.Timestamp, error) {
	parseMu.Lock()
	defer parseMu.Unlock()
	return timestamp.ParseResponse(body)
}

func parseToken(token []byte) (*timestamp.Timestamp, error) {
	parseMu.Lock()
	defer parseMu.Unlock()
	return timestamp.Parse(token)
}

func parsePKCS7(token []byte) (*pkcs7.PKCS7, error) {
	parseMu.Lock()
	defer parseMu.Unlock()
	return pkcs7.Parse(token)
}

// ErrUnavailable báo TSA không phản hồi được (nhóm transport, docs/05 mục 5.9): thử lại.
var ErrUnavailable = errors.New("TSA không khả dụng")

// ErrInvalidResponse báo phản hồi của TSA không qua được bước kiểm (từ chối, nonce lệch, mã băm
// lệch, chữ ký hoặc chứng thư không tin cậy). Không dùng token đó.
var ErrInvalidResponse = errors.New("phản hồi TSA không hợp lệ")

// Stamp là một dấu thời gian đã kiểm.
type Stamp struct {
	// Token là TimeStampToken (CMS SignedData) nguyên dạng DER, lưu vào tsa_token.
	Token []byte
	// Authority là tên chủ thể chứng thư TSA đã ký, lưu vào tsa_authority.
	Authority string
	// Time là genTime trong token, lưu vào tsa_timestamp.
	Time time.Time
}

// Client gọi TSA qua HTTP.
type Client struct {
	URL   string
	HTTP  *http.Client
	Trust *x509.CertPool
}

// maxResponseBytes giới hạn thân phản hồi đọc vào.
const maxResponseBytes = 1 << 20

// LoadTrustPool đọc tệp PEM chứa chứng thư gốc tin cậy của TSA.
func LoadTrustPool(path string) (*x509.CertPool, error) {
	b, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("đọc tệp chứng thư gốc TSA: %w", err)
	}
	pool := x509.NewCertPool()
	n := 0
	for {
		var blk *pem.Block
		blk, b = pem.Decode(b)
		if blk == nil {
			break
		}
		if blk.Type != "CERTIFICATE" {
			continue
		}
		c, err := x509.ParseCertificate(blk.Bytes)
		if err != nil {
			return nil, fmt.Errorf("chứng thư gốc TSA hỏng: %w", err)
		}
		pool.AddCert(c)
		n++
	}
	if n == 0 {
		return nil, errors.New("tệp chứng thư gốc TSA không có chứng thư nào")
	}
	return pool, nil
}

func newNonce() (*big.Int, error) {
	return rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
}

// Stamp xin dấu thời gian cho digest (SHA-256, 32 byte).
func (c *Client) Stamp(ctx context.Context, digest []byte) (Stamp, error) {
	if len(digest) != crypto.SHA256.Size() {
		return Stamp{}, errors.New("tsa: mã băm phải là SHA-256 32 byte")
	}
	nonce, err := newNonce()
	if err != nil {
		return Stamp{}, err
	}
	reqDER, err := (&timestamp.Request{HashAlgorithm: crypto.SHA256, HashedMessage: digest,
		Certificates: true, Nonce: nonce}).Marshal()
	if err != nil {
		return Stamp{}, fmt.Errorf("tsa: dựng TimeStampReq: %w", err)
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, c.URL, bytes.NewReader(reqDER))
	if err != nil {
		return Stamp{}, err
	}
	req.Header.Set("Content-Type", "application/timestamp-query")
	resp, err := c.HTTP.Do(req)
	if err != nil {
		return Stamp{}, fmt.Errorf("%w: %v", ErrUnavailable, err)
	}
	defer func() { _ = resp.Body.Close() }()
	body, err := io.ReadAll(io.LimitReader(resp.Body, maxResponseBytes))
	if err != nil {
		return Stamp{}, fmt.Errorf("%w: đọc phản hồi: %v", ErrUnavailable, err)
	}
	if resp.StatusCode >= 500 || resp.StatusCode == http.StatusTooManyRequests {
		return Stamp{}, fmt.Errorf("%w: HTTP %d", ErrUnavailable, resp.StatusCode)
	}
	if resp.StatusCode != http.StatusOK {
		return Stamp{}, fmt.Errorf("%w: HTTP %d", ErrInvalidResponse, resp.StatusCode)
	}
	return c.check(body, digest, nonce)
}

func (c *Client) check(body, digest []byte, nonce *big.Int) (Stamp, error) {
	ts, err := parseResponse(body)
	if err != nil {
		return Stamp{}, fmt.Errorf("%w: %v", ErrInvalidResponse, err)
	}
	if ts.Nonce == nil || ts.Nonce.Cmp(nonce) != 0 {
		return Stamp{}, fmt.Errorf("%w: nonce không khớp", ErrInvalidResponse)
	}
	if ts.HashAlgorithm != crypto.SHA256 || !bytes.Equal(ts.HashedMessage, digest) {
		return Stamp{}, fmt.Errorf("%w: mã băm trong token không khớp mã băm đã gửi", ErrInvalidResponse)
	}
	p7, err := parsePKCS7(ts.RawToken)
	if err != nil {
		return Stamp{}, fmt.Errorf("%w: %v", ErrInvalidResponse, err)
	}
	inter := x509.NewCertPool()
	for _, cert := range p7.Certificates {
		inter.AddCert(cert)
	}
	if err := p7.VerifyWithOpts(x509.VerifyOptions{Roots: c.Trust, Intermediates: inter, CurrentTime: ts.Time,
		KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping}}); err != nil {
		return Stamp{}, fmt.Errorf("%w: chữ ký hoặc chứng thư TSA: %v", ErrInvalidResponse, err)
	}
	signer := p7.GetOnlySigner()
	if signer == nil {
		return Stamp{}, fmt.Errorf("%w: token phải có đúng một người ký", ErrInvalidResponse)
	}
	return Stamp{Token: ts.RawToken, Authority: signer.Subject.String(), Time: ts.Time}, nil
}

// VerifyToken kiểm lại một token đã lưu (dùng cho kiểm toàn vẹn về sau): chữ ký, chuỗi chứng thư
// tại thời điểm trong token và mã băm. Không kiểm nonce vì nonce chỉ có nghĩa lúc nhận.
func VerifyToken(token, digest []byte, trust *x509.CertPool) (time.Time, error) {
	ts, err := parseToken(token)
	if err != nil {
		return time.Time{}, fmt.Errorf("%w: %v", ErrInvalidResponse, err)
	}
	if !bytes.Equal(ts.HashedMessage, digest) {
		return time.Time{}, fmt.Errorf("%w: mã băm trong token không khớp", ErrInvalidResponse)
	}
	p7, err := parsePKCS7(token)
	if err != nil {
		return time.Time{}, fmt.Errorf("%w: %v", ErrInvalidResponse, err)
	}
	inter := x509.NewCertPool()
	for _, cert := range p7.Certificates {
		inter.AddCert(cert)
	}
	if err := p7.VerifyWithOpts(x509.VerifyOptions{Roots: trust, Intermediates: inter, CurrentTime: ts.Time,
		KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping}}); err != nil {
		return time.Time{}, fmt.Errorf("%w: %v", ErrInvalidResponse, err)
	}
	return ts.Time, nil
}
