"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Lock } from "lucide-react";
import { type FormEvent, useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Badge, Button, TextField } from "@/design";
import { ME_QUERY_KEY, type Citizen } from "../session/useCitizenSession";
import { CHANNEL_LABEL, type NotificationTopic, PHONE_PATTERN, TOPIC_LABEL, withRequiredTopics } from "./accountView";
import { unitName } from "@/lib/format";

type Channel = keyof typeof CHANNEL_LABEL;

function ReadonlyRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="ac-ro">
      <dt className="lb">{label}</dt>
      <dd className="vl">
        {value}
        <span className="ac-ro__src">
          <Lock size={12} aria-hidden="true" /> Từ VNeID
        </span>
      </dd>
    </div>
  );
}

/** Thông tin định danh: chỉ đọc, lấy từ VNeID (ràng buộc 4 và 8). */
export function IdentitySection({ me }: { me: Citizen }) {
  return (
    <section className="cd ac-sec" aria-labelledby="ac-id">
      <div className="ac-sec__head">
        <h2 id="ac-id" className="cc-h3">
          Thông tin định danh
        </h2>
        <Badge tone={me.identity_level === "level_2" ? "ok" : "w"}>
          {me.identity_level === "level_2" ? "VNeID mức 2" : "VNeID mức 1"}
        </Badge>
      </div>
      <p className="cc-sub">
        Các trường dưới đây lấy từ tài khoản định danh điện tử VNeID, sàn không cho sửa. Thông tin sai cần điều chỉnh tại cơ
        quan công an nơi cư trú; lần đăng nhập sau sàn sẽ cập nhật theo.
      </p>
      <dl className="ac-ro-list">
        <ReadonlyRow label="Họ và tên" value={me.full_name} />
        <ReadonlyRow label="Số định danh cá nhân" value={me.national_id_masked} />
        <ReadonlyRow label="Ngày sinh" value={me.date_of_birth_masked ?? "—"} />
        <ReadonlyRow label="Nơi thường trú (phường, xã)" value={unitName(me.residence_admin_unit)} />
      </dl>
      {me.represented_organization ? (
        <p className="ac-org">
          Đại diện tổ chức: <strong>{me.represented_organization.name}</strong> · mã số thuế{" "}
          <span className="mono">{me.represented_organization.tax_code_masked ?? "—"}</span>
        </p>
      ) : null}
    </section>
  );
}

/** Liên hệ: sửa được, gửi PATCH /me/contact. Dữ liệu hiện có ở dạng che nên ô nhập để trống, nhập mới mới thay. */
export function ContactSection({ me }: { me: Citizen }) {
  const client = useQueryClient();
  const [phone, setPhone] = useState("");
  const [email, setEmail] = useState("");
  const [fieldError, setFieldError] = useState<string | null>(null);
  const save = useMutation({
    mutationFn: (body: { phone?: string; email?: string }) =>
      // Thân PATCH /me/contact chưa có lược đồ trong hợp đồng (ghi ở mục Cần sửa hợp đồng).
      unwrap(api.identity.PATCH("/me/contact", { body: body as Record<string, never> })),
    onSuccess: () => {
      setPhone("");
      setEmail("");
      void client.invalidateQueries({ queryKey: ME_QUERY_KEY });
    },
  });
  function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (phone !== "" && !PHONE_PATTERN.test(phone)) {
      setFieldError("Số điện thoại gồm 10 chữ số, bắt đầu bằng 0.");
      return;
    }
    if (phone === "" && email === "") {
      setFieldError("Nhập số điện thoại hoặc thư điện tử mới cần thay.");
      return;
    }
    setFieldError(null);
    save.mutate({ ...(phone ? { phone } : {}), ...(email ? { email } : {}) });
  }
  return (
    <section className="cd ac-sec" aria-labelledby="ac-contact">
      <h2 id="ac-contact" className="cc-h3">
        Thông tin liên hệ
      </h2>
      <p className="cc-sub">
        Đang dùng: điện thoại <span className="mono">{me.phone_masked ?? "chưa có"}</span> · thư điện tử{" "}
        <span className="mono">{me.email_masked ?? "chưa có"}</span>
      </p>
      <form className="ac-form" onSubmit={onSubmit} noValidate>
        <TextField
          id="ac-phone"
          label="Số điện thoại mới"
          inputMode="numeric"
          autoComplete="tel"
          value={phone}
          onChange={(e) => setPhone(e.target.value.trim())}
          error={fieldError ?? undefined}
        />
        <TextField id="ac-email" label="Thư điện tử mới" type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value.trim())} />
        <div className="cc-actions">
          <Button type="submit" disabled={save.isPending}>
            {save.isPending ? "Đang lưu…" : "Lưu thông tin liên hệ"}
          </Button>
          {save.isSuccess ? <span className="ac-saved" role="status">Đã lưu.</span> : null}
        </div>
        {save.isError ? (
          <p className="field__error" role="alert">
            {errorMessage(save.error)}
          </p>
        ) : null}
      </form>
    </section>
  );
}

/** Kênh và chủ đề thông báo. Chủ đề yêu cầu bổ sung luôn bật, không bỏ chọn được. */
export function NotificationSection({ me }: { me: Citizen }) {
  const client = useQueryClient();
  const [channels, setChannels] = useState<Channel[]>(me.notification_channels ?? ["in_app"]);
  const [topics, setTopics] = useState<NotificationTopic[]>(withRequiredTopics(me.notification_topics ?? []));
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        api.identity.PATCH("/me/contact", {
          body: { notification_channels: channels, notification_topics: withRequiredTopics(topics) } as unknown as Record<string, never>,
        }),
      ),
    onSuccess: () => void client.invalidateQueries({ queryKey: ME_QUERY_KEY }),
  });
  const toggle = <T,>(list: T[], v: T): T[] => (list.includes(v) ? list.filter((x) => x !== v) : [...list, v]);
  return (
    <section className="cd ac-sec" aria-labelledby="ac-noti">
      <h2 id="ac-noti" className="cc-h3">
        Thông báo
      </h2>
      <fieldset className="ac-fs">
        <legend className="lb">Kênh nhận thông báo</legend>
        {(Object.keys(CHANNEL_LABEL) as Channel[]).map((c) => (
          <label key={c} className="cc-check">
            <input type="checkbox" checked={channels.includes(c)} onChange={() => setChannels((l) => toggle(l, c))} />
            {CHANNEL_LABEL[c]}
          </label>
        ))}
      </fieldset>
      <fieldset className="ac-fs">
        <legend className="lb">Chủ đề</legend>
        {(Object.keys(TOPIC_LABEL) as NotificationTopic[]).map((t) => (
          <label key={t} className="cc-check">
            <input
              type="checkbox"
              checked={t === "supplement" || topics.includes(t)}
              disabled={t === "supplement"}
              onChange={() => setTopics((l) => toggle(l, t))}
            />
            {TOPIC_LABEL[t]}
          </label>
        ))}
      </fieldset>
      <div className="cc-actions">
        <Button onClick={() => save.mutate()} disabled={save.isPending || channels.length === 0}>
          {save.isPending ? "Đang lưu…" : "Lưu cài đặt thông báo"}
        </Button>
        {channels.length === 0 ? <span className="field__error">Chọn ít nhất một kênh.</span> : null}
        {save.isSuccess ? <span className="ac-saved" role="status">Đã lưu.</span> : null}
      </div>
      {save.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(save.error)}
        </p>
      ) : null}
    </section>
  );
}
