package main

import (
	"context"
	"fmt"
	"log/slog"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/config"
	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/monitor"
	"gddd-cantho/services-go/integration-gateway/internal/notary"
	"gddd-cantho/services-go/integration-gateway/internal/payment"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
	"gddd-cantho/services-go/integration-gateway/internal/treasury"
	"gddd-cantho/services-go/integration-gateway/internal/webhook"
)

// partners là bốn bộ chuyển đổi đối tác (task T3.1). Chưa có dịch vụ gRPC nào phơi chúng cho transaction-service vì
// contracts/proto chưa có PaymentGatewayService, TreasuryService, TaxService, NotaryService (báo cáo T3.1, mục Cần
// sửa hợp đồng); khi hợp đồng có, đăng ký server gRPC trên các client này.
type partners struct {
	Payment  *payment.Client
	Treasury *treasury.Client
	Tax      *tax.Client
	Notary   *notary.Client
	monitors map[string]*monitor.Monitor
	webhooks *webhook.PartnerHandler
}

func newPartnerClient(ctx context.Context, st *store.Store, code string, p config.Partner, schemaHeader string,
	logger *slog.Logger) (*connector.Client, *monitor.Monitor, error) {
	ep, err := st.Endpoint(ctx, code)
	if err != nil {
		return nil, nil, err
	}
	mon := monitor.New(code, st, st, time.Duration(ep.LatencyWarningMs)*time.Millisecond, ep.Status,
		ilis.CircuitState(ep.CircuitState), logger, nil)
	transport, _ := config.ParseDurations(p.TransportBackoff)
	rateLimit, _ := config.ParseDurations(p.RateLimitBackoff)
	c, err := connector.New(connector.Options{Endpoint: code, BaseURL: p.BaseURL, BearerToken: p.BearerToken,
		RequestSecret: []byte(p.RequestSecret), Timeout: p.HTTPTimeout, RatePerSec: p.RateLimitPerSecond,
		RateBurst: p.RateLimitBurst,
		Policy:    ilis.Policy{TransportBackoff: transport, RateLimitBackoff: rateLimit, JitterPercent: p.JitterPercent},
		Breaker:   ilis.NewBreaker(p.CircuitFailureThreshold, p.CircuitOpenDuration, nil, mon.OnCircuitChange),
		Observer:  mon, SchemaHeader: schemaHeader})
	if err != nil {
		return nil, nil, fmt.Errorf("đầu nối %s: %w", code, err)
	}
	return c, mon, nil
}

func partnerWebhook(code, path, label string, p config.Partner, parse func([]byte) (string, error),
	respond func(string, string, bool) (int, any)) webhook.Partner {
	cidrs, _ := config.ParseCIDRs(p.WebhookAllowedCIDRs)
	return webhook.Partner{Endpoint: code, Path: path, Label: label, AllowedCIDRs: cidrs, Parse: parse, Respond: respond,
		Verifier: signature.Verifier{Secrets: signature.Secrets(p.WebhookSecrets), Tolerance: p.WebhookTolerance}}
}

// wirePartners dựng bốn đầu nối (mỗi đầu nối một bộ giám sát, một bộ ngắt mạch) và ba webhook đối tác.
func wirePartners(ctx context.Context, cfg config.Config, st *store.Store, logger *slog.Logger) (*partners, error) {
	out := &partners{monitors: map[string]*monitor.Monitor{}}
	specs := []struct {
		code   string
		cfg    config.Partner
		schema string
		set    func(*connector.Client)
	}{
		// Header phiên bản lược đồ theo giả lập infra/mocks (đề xuất phía sàn).
		{payment.EndpointCode, cfg.Payment, "X-Pg-Schema-Version", func(c *connector.Client) { out.Payment = payment.New(c) }},
		{treasury.EndpointCode, cfg.Treasury, "X-Treasury-Schema-Version", func(c *connector.Client) { out.Treasury = treasury.New(c) }},
		{tax.EndpointCode, cfg.Tax, "X-Tax-Schema-Version", func(c *connector.Client) { out.Tax = tax.New(c) }},
		{notary.EndpointCode, cfg.Notary, "X-Notary-Schema-Version", func(c *connector.Client) { out.Notary = notary.New(c) }},
	}
	for _, s := range specs {
		c, mon, err := newPartnerClient(ctx, st, s.code, s.cfg, s.schema, logger)
		if err != nil {
			return nil, err
		}
		s.set(c)
		out.monitors[s.code] = mon
	}
	out.webhooks = &webhook.PartnerHandler{Receipts: st, Audit: st, Logger: logger, Partners: []webhook.Partner{
		partnerWebhook(payment.EndpointCode, "/api/v1/webhooks/payment-gateway", "Cổng thanh toán", cfg.Payment,
			webhook.ParsePayment, webhook.RespondPayment),
		partnerWebhook(treasury.EndpointCode, "/api/v1/webhooks/treasury", "Kho bạc", cfg.Treasury,
			webhook.ParseTreasury, webhook.RespondReceipt),
		partnerWebhook(notary.EndpointCode, "/api/v1/webhooks/notary", "công chứng", cfg.Notary,
			webhook.ParseNotary, webhook.RespondReceipt),
	}}
	return out, nil
}
