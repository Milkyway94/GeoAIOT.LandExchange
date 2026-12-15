#!/usr/bin/env python3
"""Sinh infra/argocd/bootstrap/applicationset-{dev,staging,prod}.yaml (task T4.8).

Danh sách bản phát hành theo môi trường nằm ở đây; ba tệp ApplicationSet là bản sinh, không sửa tay.
  python3 infra/argocd/sinh-applicationset.py          # ghi lại ba tệp
  python3 infra/argocd/sinh-applicationset.py --kiem   # thoát 1 nếu tệp đang có khác bản sinh (CI)
"""
import io, os, sys
import yaml
REPO = "https://git.can-chot.invalid/gddd/landexchange.git"
svc = ["identity-service","land-parcel-service","transaction-service","pricing-service","blockchain-service",
       "notification-service","reporting-service","document-service","integration-gateway"]
mocks = ["vneid","ilis","ca","tsa","treasury","payment-gateway","tax","notary","sms","zalo"]
def step(release):
    if release.startswith("namespace") or release.startswith("dev-"):
        return "1-nen"
    if release in ("platform-bootstrap", "db-migrate", "keycloak") or release.startswith("mock-"):
        return "2-khoi-tao"
    return "3-ung-dung"
def el(release, chart, ns, preset="values.yaml", mock=""):
    return {"release": release, "chart": chart, "ns": ns, "preset": preset, "mockName": mock, "step": step(release)}
def releases(env):
    r = []
    if env == "prod":
        r += [el("namespace-public","gddd-namespace","public"), el("namespace-internal","gddd-namespace","internal"),
              el("namespace-data","gddd-namespace","data")]
    else:
        r += [el("namespace","gddd-namespace","internal")]
    if env == "dev":
        r += [el("dev-secret-store","dev-secret-store","internal"), el("dev-backing","dev-backing","data")]
    r += [el("platform-bootstrap","platform-bootstrap","data"), el("db-migrate","db-migrate","data"),
          el("keycloak","keycloak","internal")]
    r += [el(s, s, "internal") for s in svc]
    r += [el("citizen-web","web","public"), el("admin-web","web","internal","values-admin.yaml"),
          el("api-gateway-public","api-gateway","public"), el("api-gateway-internal","api-gateway","internal","values-admin.yaml"),
          el("geo-tile","geo-tile","public")]
    if env != "prod":
        r += [el("mock-"+m, "mock", "internal", mock=m) for m in mocks]
    return r
HEAD = {
 "dev": "# dev: phát triển, tích hợp liên tục; dữ liệu sinh tự động (docs/02 mục 6.1). Tự đồng bộ.",
 "staging": "# staging: kiểm thử nghiệp vụ, diễn tập; dữ liệu đã làm mờ (docs/02 mục 6.1). Tự đồng bộ, không tự xoá.",
 "prod": "# prod: vận hành; ba namespace public/internal/data (docs/02 mục 6.1). Đồng bộ thủ công, có người duyệt.",
}
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "bootstrap")
check = "--kiem" in sys.argv
stale = []
for env in ["dev","staging","prod"]:
    auto = {"dev": {"automated": {"prune": True, "selfHeal": True}},
            "staging": {"automated": {"prune": False, "selfHeal": True}},
            "prod": {}}[env]
    base = "../../deployments/{{.deployment}}"
    doc = {
      "apiVersion": "argoproj.io/v1alpha1", "kind": "ApplicationSet",
      "metadata": {"name": f"gddd-{env}", "namespace": "argocd"},
      "spec": {
        "goTemplate": True, "goTemplateOptions": ["missingkey=error"],
        # Đồng bộ theo bậc: nền (namespace, bí mật, dữ liệu dev) -> khởi tạo (topic, lược đồ, Keycloak, giả lập) -> ứng dụng.
        # Cần bật applicationsets.enable-progressive-syncs của ArgoCD.
        "strategy": {"type": "RollingSync", "rollingSync": {"steps": [
            {"matchExpressions": [{"key": "gddd.vn/sync-step", "operator": "In", "values": [v]}]}
            for v in ["1-nen", "2-khoi-tao", "3-ung-dung"]]}},
        "generators": [{"matrix": {"generators": [
          {"git": {"repoURL": REPO, "revision": "main",
                   "files": [{"path": f"infra/argocd/deployments/*/{env}.yaml"}]}},
          {"list": {"elements": releases(env)}},
        ]}}],
        "template": {
          "metadata": {"name": "{{.deployment}}-{{.environment}}-{{.release}}",
                       "labels": {"gddd.vn/deployment": "{{.deployment}}", "gddd.vn/environment": "{{.environment}}",
                                  "gddd.vn/release": "{{.release}}", "gddd.vn/sync-step": "{{.step}}"}},
          "spec": {
            "project": "{{.project}}",
            "source": {"repoURL": REPO, "targetRevision": "{{.targetRevision}}",
                       "path": "infra/helm/charts/{{.chart}}",
                       "helm": {"releaseName": "{{.release}}",
                                "valueFiles": ["{{.preset}}", base + "/values.yaml",
                                               base + "/{{.environment}}/_global.yaml",
                                               base + "/{{.environment}}/{{.release}}.yaml"],
                                "ignoreMissingValueFiles": True,
                                "parameters": [{"name": "mockName", "value": "{{.mockName}}"}]}},
            "destination": {"server": "{{.server}}", "namespace": "{{ index .namespaces .ns }}"},
            "syncPolicy": dict(auto, **{"syncOptions": ["ServerSideApply=true"]}),
          }}}}
    f = io.StringIO()
    if True:
        f.write(HEAD[env] + "\n")
        f.write("# Mỗi bản triển khai có tệp infra/argocd/deployments/<bản triển khai>/%s.yaml thì được dựng ở môi trường này\n" % env)
        f.write("# (git generator); thêm bản triển khai mới chỉ thêm tệp đó và tệp giá trị, không sửa chart, không sửa tệp này (M-22).\n")
        f.write("# Mỗi phần tử list là một bản phát hành Helm riêng (một đường phát hành riêng mỗi service, ràng buộc 11).\n")
        f.write("# CẦN CHỐT: T4.8-GIT-REPO — địa chỉ kho mã nguồn.\n")
        yaml.safe_dump(doc, f, allow_unicode=True, sort_keys=False, width=200)
    path = os.path.join(OUT, f"applicationset-{env}.yaml")
    text = f.getvalue()
    if check:
        cur = open(path, encoding="utf-8").read() if os.path.exists(path) else ""
        if cur != text:
            stale.append(path)
    else:
        with open(path, "w", encoding="utf-8") as out:
            out.write(text)
if stale:
    print("Tệp ApplicationSet khác bản sinh, chạy lại sinh-applicationset.py:", *stale, sep="\n  ")
    sys.exit(1)
print("ApplicationSet khớp bản sinh." if check else "Đã sinh ApplicationSet.")
