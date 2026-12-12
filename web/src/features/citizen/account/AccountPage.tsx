"use client";

import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { MockNote } from "@/components/MockNote";
import { CitizenBlock } from "../shared/CitizenBlock";
import { initials, useMe } from "../session/useCitizenSession";
import { DelegationsSection, SavedListingsSection, SecuritySection } from "./AccountMisc";
import { MyDataSection } from "./AccountData";
import { ContactSection, IdentitySection, NotificationSection } from "./AccountProfile";
import { ACCOUNT_SECTIONS, accountSection } from "./accountView";

/** C-15 — Tài khoản (Account.dc.html): sáu mục ở cột trái, mục đang mở giữ trên URL (?muc=). */
export function AccountPage() {
  const params = useSearchParams();
  const section = accountSection(params.get("muc"));
  const me = useMe();
  return (
    <div className="p-narrow ac-page">
      <header className="p-head">
        <h1 className="c-page-title">Tài khoản</h1>
      </header>
      <div className="ac-layout">
        <nav className="cd ac-nav" aria-label="Mục tài khoản">
          {me.data?.data ? (
            <div className="ac-nav__who">
              <span className="ct-user__avatar" aria-hidden="true">
                {initials(me.data.data.full_name)}
              </span>
              <span>
                <strong>{me.data.data.full_name}</strong>
                <span className="cc-muted">Công dân · VNeID</span>
              </span>
            </div>
          ) : null}
          <ul>
            {ACCOUNT_SECTIONS.map((s) => (
              <li key={s.key}>
                <Link
                  href={`/tai-khoan?muc=${s.key}`}
                  className={s.key === section ? "ac-nav__item is-active" : "ac-nav__item"}
                  aria-current={s.key === section ? "page" : undefined}
                >
                  {s.label}
                </Link>
              </li>
            ))}
          </ul>
        </nav>
        <div className="ac-main">
          {section === "du-lieu" ? <MyDataSection /> : null}
          {section === "tin-da-luu" ? <SavedListingsSection /> : null}
          {section === "uy-quyen" ? <DelegationsSection /> : null}
          {section === "bao-mat" ? <SecuritySection /> : null}
          {section === "thong-tin" || section === "thong-bao" ? (
            <CitizenBlock query={me} blockName="Thông tin tài khoản" forbiddenWhat="xem tài khoản">
              {(d) =>
                !d.data ? null : section === "thong-tin" ? (
                  <>
                    <p className="ac-mock">
                      <MockNote />
                    </p>
                    <IdentitySection me={d.data} />
                    <ContactSection me={d.data} />
                  </>
                ) : (
                  <NotificationSection me={d.data} />
                )
              }
            </CitizenBlock>
          ) : null}
        </div>
      </div>
    </div>
  );
}
