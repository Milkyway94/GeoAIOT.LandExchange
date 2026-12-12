"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Check, Lock } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { type FormEvent, useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { Button, ButtonLink, TextField } from "@/design";
import { CHANNEL_LABEL, TOPIC_LABEL, type NotificationTopic } from "../account/accountView";
import { CitizenBlock } from "../shared/CitizenBlock";
import { safeReturnPath } from "../session/session";
import { ME_QUERY_KEY, useMe, type Citizen } from "../session/useCitizenSession";
import { type OnboardingErrors, type OnboardingForm, toOnboardingRequest, validateOnboarding } from "./onboardingView";
import { unitName } from "@/lib/format";

type Channel = keyof typeof CHANNEL_LABEL;

const STEPS = ["Xác thực VNeID", "Hoàn thiện thông tin", "Bắt đầu sử dụng"] as const;

function StepBar() {
  return (
    <ol className="ob-steps" aria-label="Các bước">
      {STEPS.map((s, i) => (
        <li key={s} className={i === 0 ? "ob-step is-done" : i === 1 ? "ob-step is-current" : "ob-step"} aria-current={i === 1 ? "step" : undefined}>
          <span className="ob-step__n" aria-hidden="true">
            {i === 0 ? <Check size={13} /> : i + 1}
          </span>
          {s}
        </li>
      ))}
    </ol>
  );
}

function Identity({ me }: { me: Citizen }) {
  return (
    <section className="cd ob-sec" aria-labelledby="ob-id">
      <h2 id="ob-id" className="cc-h3">
        Thông tin từ VNeID <MockNote />
      </h2>
      <dl className="ac-ro-list">
        {[
          ["Họ và tên", me.full_name],
          ["Số định danh cá nhân", me.national_id_masked],
          ["Ngày sinh", me.date_of_birth_masked ?? "—"],
          ["Nơi thường trú (phường, xã)", unitName(me.residence_admin_unit)],
        ].map(([k, v]) => (
          <div key={k} className="ac-ro">
            <dt className="lb">{k}</dt>
            <dd className="vl">
              {v}
              <span className="ac-ro__src">
                <Lock size={12} aria-hidden="true" /> Từ VNeID
              </span>
            </dd>
          </div>
        ))}
      </dl>
      <p className="cc-sub">Các trường này không sửa được trên sàn. Thông tin sai cần điều chỉnh tại cơ quan công an nơi cư trú.</p>
    </section>
  );
}

function initialForm(me: Citizen): OnboardingForm {
  return {
    phone: "",
    email: "",
    channels: me.notification_channels?.length ? me.notification_channels : ["in_app", "sms"],
    topics: ["case_state", "supplement", "financial"],
    actingAs: "individual",
    organizationId: me.represented_organization?.id ?? null,
    acceptTerms: false,
    consentCaseProcessing: false,
    consentNotification: true,
    consentNewsletter: false,
  };
}

function OnboardingForm({ me }: { me: Citizen }) {
  const router = useRouter();
  const params = useSearchParams();
  const client = useQueryClient();
  const [f, setF] = useState<OnboardingForm>(() => initialForm(me));
  const [errors, setErrors] = useState<OnboardingErrors>({});
  const submit = useMutation({
    mutationFn: () => unwrap(api.identity.POST("/me/onboarding", { body: toOnboardingRequest(f) })),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ME_QUERY_KEY });
      router.replace(safeReturnPath(params.get("quay_lai")));
    },
  });
  const set = <K extends keyof OnboardingForm>(k: K, v: OnboardingForm[K]) => setF((x) => ({ ...x, [k]: v }));
  const toggle = <T,>(list: T[], v: T): T[] => (list.includes(v) ? list.filter((x) => x !== v) : [...list, v]);
  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const found = validateOnboarding(f);
    setErrors(found);
    if (Object.keys(found).length === 0) submit.mutate();
  }
  const org = me.represented_organization;
  return (
    <form onSubmit={onSubmit} noValidate className="ob-form">
      <section className="cd ob-sec" aria-labelledby="ob-role">
        <h2 id="ob-role" className="cc-h3">
          Bạn tham gia với tư cách
        </h2>
        <label className="cc-radio">
          <input type="radio" name="acting_as" checked={f.actingAs === "individual"} onChange={() => set("actingAs", "individual")} />
          <span>
            <strong>Cá nhân</strong>
            <span className="cc-muted"> — giao dịch thửa đất đứng tên chính bạn</span>
          </span>
        </label>
        <label className={org ? "cc-radio" : "cc-radio is-disabled"}>
          <input
            type="radio"
            name="acting_as"
            disabled={!org}
            checked={f.actingAs === "organization_representative"}
            onChange={() => set("actingAs", "organization_representative")}
          />
          <span>
            <strong>Đại diện tổ chức</strong>
            <span className="cc-muted">
              {org ? ` — ${org.name}` : " — tài khoản VNeID của bạn chưa gắn với tổ chức nào (cần tài khoản định danh tổ chức)"}
            </span>
          </span>
        </label>
        <label className="cc-radio is-disabled">
          <input type="radio" name="acting_as" disabled />
          <span>
            <strong>Người được uỷ quyền</strong>
            <span className="cc-muted">
              {" "}
              — cần văn bản uỷ quyền có công chứng hoặc chứng thực. Chức năng nộp văn bản uỷ quyền trên sàn chưa mở; liên hệ
              chi nhánh Văn phòng Đăng ký đất đai.
            </span>
          </span>
        </label>
      </section>

      <section className="cd ob-sec" aria-labelledby="ob-contact">
        <h2 id="ob-contact" className="cc-h3">
          Liên hệ và thông báo
        </h2>
        <div className="ob-grid2">
          <TextField
            id="ob-phone"
            label="Số điện thoại"
            required
            inputMode="numeric"
            autoComplete="tel"
            value={f.phone}
            onChange={(e) => set("phone", e.target.value.trim())}
            error={errors.phone}
            hint="Dùng để nhận thông báo về hồ sơ, không dùng để đăng nhập."
          />
          <TextField id="ob-email" label="Thư điện tử" type="email" autoComplete="email" value={f.email} onChange={(e) => set("email", e.target.value.trim())} error={errors.email} />
        </div>
        <fieldset className="ac-fs">
          <legend className="lb">Kênh nhận thông báo</legend>
          {(Object.keys(CHANNEL_LABEL) as Channel[]).map((c) => (
            <label key={c} className="cc-check">
              <input type="checkbox" checked={f.channels.includes(c)} onChange={() => set("channels", toggle(f.channels, c))} />
              {CHANNEL_LABEL[c]}
            </label>
          ))}
          {errors.channels ? <span className="field__error" role="alert">{errors.channels}</span> : null}
        </fieldset>
        <fieldset className="ac-fs">
          <legend className="lb">Chủ đề muốn nhận</legend>
          {(Object.keys(TOPIC_LABEL) as NotificationTopic[]).map((t) => (
            <label key={t} className="cc-check">
              <input
                type="checkbox"
                checked={t === "supplement" || f.topics.includes(t)}
                disabled={t === "supplement"}
                onChange={() => set("topics", toggle(f.topics, t))}
              />
              {TOPIC_LABEL[t]}
            </label>
          ))}
        </fieldset>
      </section>

      <section className="cd ob-sec" aria-labelledby="ob-consent">
        <h2 id="ob-consent" className="cc-h3">
          Điều khoản và đồng ý xử lý dữ liệu cá nhân
        </h2>
        <label className="cc-check">
          <input type="checkbox" checked={f.acceptTerms} onChange={() => set("acceptTerms", !f.acceptTerms)} aria-invalid={errors.terms ? true : undefined} />
          <span>
            Tôi đã đọc và đồng ý{" "}
            <Link href="/dieu-khoan" className="cc-link" target="_blank" rel="noopener noreferrer">
              Điều khoản sử dụng
            </Link>{" "}
            <span className="field__req">(bắt buộc)</span>
          </span>
        </label>
        {errors.terms ? <span className="field__error" role="alert">{errors.terms}</span> : null}
        <label className="cc-check">
          <input
            type="checkbox"
            checked={f.consentCaseProcessing}
            onChange={() => set("consentCaseProcessing", !f.consentCaseProcessing)}
            aria-invalid={errors.caseProcessing ? true : undefined}
          />
          <span>
            Đồng ý cho sàn xử lý dữ liệu cá nhân để giải quyết hồ sơ giao dịch <span className="field__req">(bắt buộc)</span>
          </span>
        </label>
        {errors.caseProcessing ? <span className="field__error" role="alert">{errors.caseProcessing}</span> : null}
        <label className="cc-check">
          <input type="checkbox" checked={f.consentNotification} onChange={() => set("consentNotification", !f.consentNotification)} />
          Đồng ý nhận thông báo tiến độ hồ sơ qua các kênh đã chọn
        </label>
        <label className="cc-check">
          <input type="checkbox" checked={f.consentNewsletter} onChange={() => set("consentNewsletter", !f.consentNewsletter)} />
          Nhận thông tin chính sách, quy hoạch (không bắt buộc, rút lại được trong mục Tài khoản)
        </label>
      </section>

      {submit.isError ? (
        <p className="cd cd--alert-err ob-error" role="alert">
          {errorMessage(submit.error)}
        </p>
      ) : null}
      <div className="ob-actions">
        <ButtonLink href="/tong-quan" variant="secondary">
          Để sau
        </ButtonLink>
        <Button type="submit" disabled={submit.isPending}>
          {submit.isPending ? "Đang lưu…" : "Hoàn tất và bắt đầu"}
        </Button>
      </div>
    </form>
  );
}

function SideInfo({ me }: { me: Citizen | undefined }) {
  return (
    <aside className="p-side ob-side">
      <section className="cd ob-info">
        <h2 className="cc-h4">Mức xác thực của bạn</h2>
        <p className="cc-sub">
          {me?.identity_level === "level_2"
            ? "VNeID mức 2 — đủ điều kiện nộp hồ sơ giao dịch và ký số."
            : "VNeID mức 1 — chỉ tra cứu được; cần nâng lên mức 2 để nộp hồ sơ."}
        </p>
      </section>
      <section className="cd ob-info">
        <h2 className="cc-h4">Vì sao không phải nộp ảnh CCCD?</h2>
        <p className="cc-sub">
          Giấy tờ nhân thân lấy trực tiếp từ VNeID, có giá trị như bản gốc. Bạn không cần chụp hay tải lên căn cước, hộ khẩu.
        </p>
      </section>
      <section className="cd ob-info">
        <h2 className="cc-h4">Chưa có VNeID mức 2?</h2>
        <p className="cc-sub">Đăng ký tại công an phường, xã nơi cư trú; mang theo căn cước gắn chip.</p>
      </section>
      <section className="cd ob-info">
        <h2 className="cc-h4">Người nước ngoài, người Việt Nam định cư ở nước ngoài</h2>
        <p className="cc-sub">Liên hệ trực tiếp chi nhánh Văn phòng Đăng ký đất đai để được hướng dẫn thủ tục.</p>
      </section>
    </aside>
  );
}

/** C-06 — Hoàn thiện hồ sơ lần đầu (Onboarding.dc.html). Khung tối giản riêng, không có điều hướng chính. */
export function OnboardingPage() {
  const me = useMe();
  return (
    <div className="p-narrow ob-page">
      <header className="p-head">
        <StepBar />
        <h1 className="c-page-title">Hoàn thiện thông tin tài khoản</h1>
        <p className="p-lead">Một lần duy nhất. Thông tin định danh đã có từ VNeID; bạn chỉ cần bổ sung liên hệ và xác nhận đồng ý.</p>
      </header>
      <div className="p-grid">
        <div className="p-col">
          {/* Không đọc được định danh thì chặn cả luồng: không cho khai liên hệ khi chưa biết là ai. */}
          <CitizenBlock query={me} blockName="Thông tin từ VNeID" forbiddenWhat="hoàn thiện tài khoản">
            {(d) =>
              d.data ? (
                <>
                  <Identity me={d.data} />
                  <OnboardingForm me={d.data} />
                </>
              ) : null
            }
          </CitizenBlock>
        </div>
        <SideInfo me={me.data?.data} />
      </div>
    </div>
  );
}
