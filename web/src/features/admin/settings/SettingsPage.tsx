"use client";

import Link from "next/link";
import { useState } from "react";
import { QueryBlock } from "@/components/QueryBlock";
import { Tabs } from "@/design";
import { Flash } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel } from "../common/ui";
import { LedgerGroup } from "./LedgerGroup";
import { useSettings } from "./queries";
import { AutomationRules, SettingRows } from "./SettingRows";
import { AdminCatalogCard, LandPriceCard, RecentChanges } from "./SettingsSide";
import { byGroup, type SystemSetting } from "./settingsModel";

type TabKey = "rules" | "catalog" | "price" | "forms" | "notify";

const TABS: readonly { key: TabKey; label: string }[] = [
  { key: "rules", label: "Quy tắc nghiệp vụ & SLA" },
  { key: "catalog", label: "Danh mục hành chính" },
  { key: "price", label: "Bảng giá đất & hệ số K" },
  { key: "forms", label: "Biểu mẫu & văn bản" },
  { key: "notify", label: "Thông báo gửi công dân" },
];

function RulesTab({ settings, onDone }: { settings: readonly SystemSetting[]; onDone: (m: string) => void }) {
  return (
    <>
      <Panel title="Thời hạn xử lý từng bước" id="st-sla">
        <p className="a-hint a-pad">Quá thời hạn, hệ thống tự cảnh báo cán bộ phụ trách và lãnh đạo khu vực.</p>
        <SettingRows settings={byGroup(settings, "sla")} onDone={onDone} emptyText="Chưa có thời hạn nào được khai báo." />
      </Panel>
      <Panel title="Ngưỡng kiểm soát" id="st-threshold">
        <p className="a-hint a-pad">Các mốc khiến hồ sơ phải qua kiểm soát chặt hơn.</p>
        <SettingRows settings={byGroup(settings, "control_threshold")} onDone={onDone} emptyText="Chưa có ngưỡng kiểm soát nào." />
      </Panel>
      <Panel title="Quy tắc tự động" id="st-auto">
        <p className="a-hint a-pad">Những việc hệ thống tự làm, không chờ cán bộ thao tác.</p>
        <AutomationRules settings={byGroup(settings, "automation")} onDone={onDone} />
      </Panel>
      <LedgerGroup settings={settings} onDone={onDone} />
    </>
  );
}

/** Nhóm Biểu mẫu và văn bản chỉ là lối vào ba màn A-15, A-21, A-18 (docs/07 A-12). */
function FormsTab({ settings, onDone }: { settings: readonly SystemSetting[]; onDone: (m: string) => void }) {
  return (
    <Panel title="Biểu mẫu & văn bản" id="st-forms">
      <ul className="a-list a-pad">
        <li>
          <Link className="a-link" href="/admin/bieu-mau">Biểu mẫu và mẫu thông báo →</Link>
          <p className="a-sub">Soạn bản nháp và phát hành là hai bước của hai người khác nhau.</p>
        </li>
        <li>
          <Link className="a-link" href="/admin/tin-tuc">Quản lý tin tức và thông báo →</Link>
        </li>
        <li>
          <Link className="a-link" href="/admin/thoi-han-luu-tru">Thời hạn lưu trữ dữ liệu →</Link>
        </li>
      </ul>
      <SettingRows settings={byGroup(settings, "template")} onDone={onDone} emptyText="Nhóm biểu mẫu chưa có khoá cấu hình riêng." />
    </Panel>
  );
}

/** A-12 Cài đặt hệ thống — theo Settings.dc.html. Mọi thay đổi ghi nhật ký kiểm toán (BR-023). */
export function SettingsPage() {
  const q = useSettings();
  const can = useCan();
  const [tab, setTab] = useState<TabKey>("rules");
  const [flash, setFlash] = useState<string | null>(null);
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Mọi thay đổi cấu hình đều ghi vào nhật ký kiểm toán kèm người thực hiện</p>}
        actions={
          <>
            <Link className="btn btn--secondary btn--sm" href="#lich-su">
              Lịch sử thay đổi
            </Link>
            <DisabledAction label="Lưu thay đổi" reason="Mỗi khoá lưu riêng kèm lý do bằng nút Sửa; hợp đồng chưa có đường lưu cả nhóm." />
          </>
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <QueryBlock query={q} blockName="Cấu hình hệ thống" forbiddenWhat="xem cấu hình hệ thống" isEmpty={(d) => d.length === 0} empty={{ title: "Chưa đọc được khoá cấu hình nào", reason: "Máy chủ trả danh sách cấu hình rỗng." }}>
        {(settings) => (
          <>
            <div className="cd a-block a-block__head--tabs">
              <Tabs items={TABS} value={tab} onChange={setTab} label="Nhóm cấu hình" idPrefix="st" />
            </div>
            <div className="a-cases" id="st-panel" role="tabpanel" aria-labelledby={`st-tab-${tab}`}>
              <div className="a-stack">
                {tab === "rules" ? <RulesTab settings={settings} onDone={setFlash} /> : null}
                {tab === "catalog" ? (
                  <Panel title="Danh mục hành chính" id="st-cat-main">
                    <SettingRows settings={byGroup(settings, "admin_catalog")} onDone={setFlash} emptyText="Chưa có khoá danh mục hành chính." />
                  </Panel>
                ) : null}
                {tab === "price" ? (
                  <Panel title="Bảng giá đất & hệ số K" id="st-price-main">
                    <SettingRows settings={byGroup(settings, "land_price")} onDone={setFlash} emptyText="Bảng giá và hệ số K đọc từ dịch vụ giá đất, xem khối bên phải." />
                  </Panel>
                ) : null}
                {tab === "forms" ? <FormsTab settings={settings} onDone={setFlash} /> : null}
                {tab === "notify" ? (
                  <Panel title="Thông báo gửi công dân" id="st-notify">
                    <SettingRows settings={byGroup(settings, "notification")} onDone={setFlash} emptyText="Chưa có khoá cấu hình thông báo." />
                    <p className="a-pad">
                      <Link className="a-link" href="/admin/bieu-mau">Mẫu thông báo gửi công dân →</Link>
                    </p>
                  </Panel>
                ) : null}
                <RecentChanges settings={settings} pageSize={20} full />
              </div>
              <aside className="a-cases__side" aria-label="Thông tin bổ trợ">
                <AdminCatalogCard settings={settings} />
                <LandPriceCard canImport={can("config.land_price")} />
                <RecentChanges settings={settings} />
              </aside>
            </div>
          </>
        )}
      </QueryBlock>
    </>
  );
}
