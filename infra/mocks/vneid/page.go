package main

// Trang "đồng ý chia sẻ thông tin" thay cho bước xác thực trên ứng dụng VNeID. Ghi rõ là giả lập.

import (
	"html/template"
	"net/http"
)

type consentPage struct {
	RequestID       string
	Citizens        []Citizen
	Scenarios       []string
	DefaultScenario string
}

var consentTmpl = template.Must(template.New("consent").Parse(`<!doctype html>
<html lang="vi">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>VNeID — môi trường giả lập</title>
<style>
body{font-family:system-ui,sans-serif;margin:0;background:#F5F7F8;color:#17212B}
main{max-width:640px;margin:32px auto;padding:24px;background:#fff;border:1px solid #DDE3E8;border-radius:8px}
.warn{background:#FFFBEB;color:#A16207;border:1px solid #F3D9A4;padding:10px 12px;border-radius:6px;font-weight:600}
label.row{display:block;padding:10px 12px;border:1px solid #DDE3E8;border-radius:6px;margin:8px 0;cursor:pointer}
label.row:hover{border-color:#164E63}
small{color:#52606D}
button{height:40px;padding:0 16px;border-radius:6px;border:1px solid #164E63;font-size:14px;cursor:pointer}
.ok{background:#164E63;color:#fff}.no{background:#fff;color:#164E63}
</style>
</head>
<body>
<main>
<p class="warn">MÔI TRƯỜNG GIẢ LẬP — không phải VNeID thật. Dữ liệu dưới đây là dữ liệu giả lập.</p>
<h1>Chia sẻ thông tin định danh</h1>
<p>Sàn giao dịch đất đai TP Cần Thơ đề nghị nhận: họ và tên, số định danh cá nhân, ngày sinh, nơi thường trú, mức định danh.</p>
<form method="post" action="authorize/decision">
<input type="hidden" name="request_id" value="{{.RequestID}}">
<fieldset>
<legend>Chọn công dân giả lập</legend>
{{range $i, $c := .Citizens}}
<label class="row"><input type="radio" name="sub" value="{{$c.Sub}}" {{if eq $i 0}}checked{{end}}>
{{$c.FullName}} <small>— {{$c.MaskedID}} — {{$c.IdentityLevel}}{{if $c.Organization}} — đại diện {{$c.Organization.Name}}{{end}}</small></label>
{{end}}
</fieldset>
<p><label>Kịch bản lỗi của giả lập
<select name="scenario">
{{range .Scenarios}}<option value="{{.}}" {{if eq . $.DefaultScenario}}selected{{end}}>{{.}}</option>{{end}}
</select></label></p>
<button class="ok" type="submit" name="decision" value="approve">Đồng ý</button>
<button class="no" type="submit" name="decision" value="deny">Từ chối</button>
</form>
</main>
</body>
</html>
`))

func renderConsent(w http.ResponseWriter, p consentPage) {
	w.Header().Set("Content-Type", "text/html; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.Header().Set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; form-action 'self' http: https:; frame-ancestors 'none'")
	_ = consentTmpl.Execute(w, p)
}
