#!/usr/bin/env python3
"""Kiểm chart Helm và ApplicationSet của sàn (task T4.8). Thoát khác 0 khi có lỗi.

Dựng lại đúng cách ArgoCD dựng: với mỗi bản triển khai (infra/argocd/deployments/<bản>/<môi trường>.yaml) và mỗi phần tử
list của ApplicationSet môi trường đó, chạy helm lint và helm template với cùng chuỗi tệp giá trị
(preset trong chart < deployments/<bản>/values.yaml < <môi trường>/_global.yaml < <môi trường>/<bản phát hành>.yaml).
Manifest ghi ra thư mục --out để kubeconform kiểm tiếp.

Kiểm thêm:
- Không có Secret dựng sẵn trong manifest (bí mật chỉ qua ExternalSecret); biến môi trường mang tên kiểu mật khẩu,
  token, khoá, muối không có giá trị chữ (phải là secretKeyRef hoặc $(BIẾN) tham chiếu bí mật).
- Kho bí mật giả chỉ ở dev, mọi giá trị bắt đầu bằng dev-.
- redirect_uri của ứng dụng điện thoại (docs/04 QT-VR7, task T4.19): KC_CITIZEN_APP_REDIRECT_URI của keycloak bằng
  Gddd__CitizenLogin__AllowedRedirectUris__1 của identity-service trong cùng bản triển khai và môi trường.
- Ca âm: guard từ chối khoá tắt ghi mốc (ràng buộc 6), lớp primary none, thiếu loại ghi mốc tức thời, giả lập ở prod,
  dev-backing ngoài dev; ca dương: lớp Besu dựng được khi khai đủ.

Chạy (cần helm 3 và PyYAML; Makefile/CI chạy trong ảnh alpine/helm):
  python3 infra/helm/kiem-tra-chart.py --out /tmp/gddd-manifest
"""
import argparse
import glob
import os
import re
import subprocess
import sys

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
HELM = os.path.join(ROOT, "infra", "helm")
ARGO = os.path.join(ROOT, "infra", "argocd")
ENVS = ["dev", "staging", "prod"]
SECRET_NAME = re.compile(r"(PASSWORD|PASS$|SECRET|TOKEN|PEPPER|_KEY$|ACCESSKEY|SECRETKEY|SALT)", re.I)
SECRET_NAME_ALLOW = re.compile(r"(_FILE$|_CLIENT_ID$|ClientId$|KeyId$|_POLICY$)")

errors = []


def err(msg):
    errors.append(msg)
    print("LỖI:", msg)


def helm(args, expect_ok=True):
    p = subprocess.run(["helm", *args], cwd=ROOT, capture_output=True, text=True)
    return p.returncode, p.stdout, p.stderr


def releases(env):
    with open(os.path.join(ARGO, "bootstrap", f"applicationset-{env}.yaml"), encoding="utf-8") as f:
        doc = yaml.safe_load(f)
    gens = doc["spec"]["generators"][0]["matrix"]["generators"]
    return [g for g in gens if "list" in g][0]["list"]["elements"]


def value_args(deployment, env, el):
    chart_dir = os.path.join(HELM, "charts", el["chart"])
    files = [os.path.join(chart_dir, el["preset"]),
             os.path.join(HELM, "deployments", deployment, "values.yaml"),
             os.path.join(HELM, "deployments", deployment, env, "_global.yaml"),
             os.path.join(HELM, "deployments", deployment, env, el["release"] + ".yaml")]
    args = []
    for f in files:
        if os.path.exists(f):  # ignoreMissingValueFiles của ArgoCD
            args += ["-f", os.path.relpath(f, ROOT)]
    args += ["--set-string", "mockName=" + el["mockName"]]
    return os.path.relpath(chart_dir, ROOT), args


def check_manifest(name, text):
    for doc in yaml.safe_load_all(text):
        if not doc:
            continue
        kind = doc.get("kind")
        if kind == "Secret":
            err(f"{name}: có Secret dựng sẵn ({doc['metadata']['name']}); bí mật chỉ qua ExternalSecret")
        spec = (doc.get("spec") or {})
        tmpl = spec.get("template", {}).get("spec") if kind in ("Deployment", "Job") else None
        if not tmpl:
            continue
        for c in tmpl.get("containers", []) + tmpl.get("initContainers", []):
            for e in c.get("env", []) or []:
                n = e["name"]
                if "value" not in e or SECRET_NAME_ALLOW.search(n) or not SECRET_NAME.search(n):
                    continue
                v = str(e["value"])
                if v and not re.search(r"\$\([A-Z_]+\)", v):
                    err(f"{name}: biến {n} mang giá trị chữ, phải lấy từ Secret")
            for e in c.get("env", []) or []:
                v = str(e.get("value", ""))
                if re.search(r"(Password|PASSWORD|:)[=]?dev-", v) or re.search(r"://[^:/]+:dev-", v):
                    err(f"{name}: biến {e['name']} chứa mật khẩu chữ")


def container_env(text, var):
    for doc in yaml.safe_load_all(text):
        tmpl = ((doc or {}).get("spec") or {}).get("template", {}).get("spec") if (doc or {}).get("kind") == "Deployment" else None
        for c in (tmpl or {}).get("containers", []):
            for e in c.get("env", []) or []:
                if e["name"] == var:
                    return str(e.get("value", ""))
    return None


RL_REF = re.compile(r"\$\{\{\s*(GATEWAY_RL_[A-Z0-9_]+)\s*\}\}")


def check_gateway_rate_limits(name, chart_dir, text):
    """Mọi GATEWAY_RL_* mà tuyến APISIX đọc phải khai trong nginx_config.envs (config.yaml) và được
    Deployment của api-gateway nhận giá trị non-empty (values.gateway.rateLimits)."""
    files = os.path.join(ROOT, chart_dir, "files", "apisix")
    with open(os.path.join(files, "config.yaml"), encoding="utf-8") as f:
        conf = yaml.safe_load(f) or {}
    declared = set(((conf.get("nginx_config") or {}).get("envs") or []))
    refs = set()
    for fn in ("apisix-public.yaml", "apisix-admin.yaml"):
        with open(os.path.join(files, fn), encoding="utf-8") as f:
            refs |= set(RL_REF.findall(f.read()))
    for var in sorted(refs):
        if var not in declared:
            err(f"{name}: biến {var} dùng trong tuyến nhưng thiếu trong nginx_config.envs của config.yaml")
        if not container_env(text, var):
            err(f"{name}: biến {var} dùng trong tuyến nhưng Deployment không nhận giá trị (values.gateway.rateLimits)")


def check_app_redirect(name, rendered):
    """QT-VR7: Keycloak và identity-service khai cùng redirect_uri của ứng dụng (thiếu một bên là lỗi)."""
    kc = rendered.get("keycloak")
    ids = rendered.get("identity-service")
    if kc is None or ids is None:
        return
    a = container_env(kc, "KC_CITIZEN_APP_REDIRECT_URI")
    b = container_env(ids, "Gddd__CitizenLogin__AllowedRedirectUris__1")
    web = container_env(ids, "Gddd__CitizenLogin__AllowedRedirectUris__0")
    if b:
        ok = a == b
    else:
        ok = a == web  # bản triển khai không có ứng dụng: Keycloak chỉ còn cổng web
    if not ok:
        err(f"{name}: redirect_uri ứng dụng lệch giữa keycloak ({a}) và identity-service ({b})")
    else:
        print(f"QT-VR7 khớp: {name} keycloak và identity-service cùng {a}")


def deployments_for(env):
    return sorted(os.path.basename(os.path.dirname(p))
                  for p in glob.glob(os.path.join(ARGO, "deployments", "*", f"{env}.yaml")))


def render_all(out):
    count = 0
    for env in ENVS:
        els = releases(env)
        for d in deployments_for(env):
            with open(os.path.join(ARGO, "deployments", d, f"{env}.yaml"), encoding="utf-8") as f:
                meta = yaml.safe_load(f)
            if meta.get("deployment") != d or meta.get("environment") != env:
                err(f"infra/argocd/deployments/{d}/{env}.yaml: deployment/environment không khớp đường dẫn")
            rendered = {}
            for el in els:
                chart, args = value_args(d, env, el)
                name = f"{d}/{env}/{el['release']}"
                rc, so, se = helm(["lint", chart, *args])
                if rc != 0:
                    err(f"helm lint {name}:\n{so}{se}")
                    continue
                ns = meta["namespaces"][el["ns"]]
                rc, so, se = helm(["template", el["release"], chart, "--namespace", ns, *args])
                if rc != 0:
                    err(f"helm template {name}:\n{se}")
                    continue
                check_manifest(name, so)
                if el["chart"] == "api-gateway":
                    check_gateway_rate_limits(name, chart, so)
                rendered[el["release"]] = so
                path = os.path.join(out, d, env, el["release"] + ".yaml")
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8") as f:
                    f.write(so)
                count += 1
            check_app_redirect(f"{d}/{env}", rendered)
    print(f"Đã lint và dựng {count} bản phát hành.")


def expect_fail(label, chart, args, needle):
    rc, so, se = helm(["template", "x", chart, *args])
    if rc == 0:
        err(f"ca âm '{label}': helm template phải thất bại nhưng thành công")
    elif needle not in se:
        err(f"ca âm '{label}': thất bại nhưng thiếu thông báo '{needle}':\n{se}")
    else:
        print(f"Ca âm đạt: {label}")


def negative_cases():
    dev = ["-f", "infra/helm/deployments/can-tho/values.yaml", "-f", "infra/helm/deployments/can-tho/dev/_global.yaml"]
    prod = ["-f", "infra/helm/deployments/can-tho/values.yaml", "-f", "infra/helm/deployments/can-tho/prod/_global.yaml"]
    bc = "infra/helm/charts/blockchain-service"
    bcdev = dev + ["-f", "infra/helm/deployments/can-tho/dev/blockchain-service.yaml"]
    for var in ["GDDD_DISABLE_ANCHORING", "GDDD_LEDGER_SKIP", "GDDD_ANCHOR_ENABLED", "GDDD_ANCHOR_DISABLE"]:
        expect_fail(f"khoá tắt ghi mốc {var}", bc, bcdev + ["--set-string", f"env.{var}=true"], "ràng buộc 6")
    expect_fail("khoá tắt ghi mốc ở service khác", "infra/helm/charts/transaction-service",
                dev + ["--set-string", "env.GDDD_SKIP_ANCHOR=true"], "ràng buộc 6")
    expect_fail("lớp primary none", bc, bcdev + ["--set-string", "ledger.primaryNetwork=none"], "ràng buộc 6")
    expect_fail("thiếu privacy_request_decision trong ghi mốc tức thời", bc,
                bcdev + ["--set-string", "env.GDDD_ANCHOR_IMMEDIATE_TYPES=case_approval\\,case_rejection\\,legal_data_change\\,restriction_add"],
                "privacy_request_decision")
    expect_fail("thiếu loại ghi mốc tức thời", bc,
                bcdev + ["--set-string", "env.GDDD_ANCHOR_IMMEDIATE_TYPES=case_approval\\,case_rejection"], "ràng buộc 6")
    expect_fail("giả lập ở prod", "infra/helm/charts/mock", prod + ["--set-string", "mockName=ilis"], "prod")
    expect_fail("dev-backing ngoài dev", "infra/helm/charts/dev-backing", prod, "chỉ dùng cho")
    expect_fail("kho bí mật giả ngoài dev", "infra/helm/charts/dev-secret-store", prod, "chỉ dùng cho")
    expect_fail("giá trị kho giả không có tiền tố dev-", "infra/helm/charts/dev-secret-store",
                dev + ["--set-string", "storeName=x,keyPrefix=y,secrets.a.b=mat-khau-that"], "dev-")
    expect_fail("dữ liệu giả lập ngoài dev", "infra/helm/charts/db-migrate", prod + ["--set", "seedDevData=true"], "seedDevData")
    expect_fail("Keycloak tin mọi proxy", "infra/helm/charts/keycloak",
                dev + ["-f", "infra/helm/deployments/can-tho/dev/keycloak.yaml", "--set-string", "keycloak.proxyTrustedAddresses="],
                "proxyTrustedAddresses")
    expect_fail("cụm quản trị thiếu dải IP", "infra/helm/charts/api-gateway",
                dev + ["-f", "infra/helm/charts/api-gateway/values-admin.yaml"], "T1.9-ADMIN-CIDR")
    # Ca dương: lớp Besu (giá trị giả lập để dựng thử; chain ID, địa chỉ thật là CẦN CHỐT: CC-214).
    rc, so, se = helm(["template", "x", bc, *bcdev, "--set-string",
                       "ledger.secondaryNetwork=besu,besu.rpcUrl=http://besu-rpc.gia-lap.invalid:8545,besu.chainId=1,"
                       "besu.contractAddress=0x0000000000000000000000000000000000000001"])
    if rc != 0 or "GDDD_BESU_SIGNER_KEY_FILE" not in so or "besu-signer-key" not in so:
        err(f"ca dương lớp Besu không dựng được hoặc thiếu khoá ký:\n{se}")
    else:
        print("Ca dương đạt: lớp Besu (secondary) dựng được, khoá ký qua ExternalSecret")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    render_all(a.out)
    negative_cases()
    if errors:
        print(f"{len(errors)} lỗi.")
        sys.exit(1)
    print("Chart và ApplicationSet sạch.")


if __name__ == "__main__":
    main()
