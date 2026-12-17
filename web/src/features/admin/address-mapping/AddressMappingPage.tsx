"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable } from "@/design";
import { formatDate, formatInt } from "@/lib/format";
import { useOfficerAdminUnits } from "../common/adminUnits";
import { Flash, FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { UnitName } from "../common/UnitName";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import {
  CONFIDENCE_VIEW,
  KIND_LABEL,
  legacyProvinceOptions,
  legacyProvinceName,
  mappingKind,
  oneToManyGroups,
  type Confidence,
  type Mapping,
} from "./mappingModel";

type ResolutionParcel = NonNullable<Lp["schemas"]["AdminParcel"]> & { legacy_address_text?: string | null; legacy_admin_unit?: Lp["schemas"]["AdminUnitRef"] | null };
const MAX_PAGES = 5;
const NOTE_MIN = 10;

async function fetchAllMappings(): Promise<{ rows: Mapping[]; total: number | null }> {
  const rows: Mapping[] = [];
  let total: number | null = null;
  for (let page = 1; page <= MAX_PAGES; page += 1) {
    const b = await unwrap(api.landParcel.GET("/admin/admin-units/mappings", { params: { query: { page, page_size: 100 } } }));
    rows.push(...(b.data ?? []));
    total = b.meta?.total_items ?? total;
    if (page >= (b.meta?.total_pages ?? 1)) break;
  }
  return { rows, total };
}

function ConfirmDialog({ parcel, targets, onClose, onDone }: { parcel: ResolutionParcel; targets: readonly Mapping[]; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [code, setCode] = useState("");
  const [note, setNote] = useState("");
  return (
    <FormDialog
      title={`Xác định phường, xã cho thửa ${parcel.parcel_code}`}
      lead={
        <p>
          Tờ bản đồ {parcel.map_sheet_no ?? "—"}, số thửa {parcel.parcel_no ?? "—"}. Địa chỉ trên Giấy chứng nhận giữ nguyên văn; sàn chỉ gắn thêm ánh xạ sang
          đơn vị hiện hành. Thao tác ghi nhật ký kiểm toán kèm cán bộ thực hiện.
        </p>
      }
      submitLabel="Xác nhận phường, xã"
      onClose={onClose}
      validate={() => (code ? requireText(note, "Căn cứ xác định", NOTE_MIN) : "Chọn phường, xã hiện hành theo tờ bản đồ và số thửa.")}
      onSubmit={() => unwrap(api.landParcel.POST("/admin/parcels/{id}/confirm-admin-unit", { params: { path: { id: parcel.id } }, body: { admin_unit_code: code, note: note.trim() } }))}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: ["admin", "address-resolution"] });
        onDone(`Đã xác nhận phường, xã hiện hành cho thửa ${parcel.parcel_code}.`);
      }}
    >
      <fieldset className="a-checks">
        <legend className="field__label">Phường, xã hiện hành <span className="field__req">(bắt buộc)</span></legend>
        {targets.map((t) => (
          <label key={t.id} className="a-check">
            <input type="radio" name="am-target" value={t.new_unit_code} checked={code === t.new_unit_code} onChange={() => setCode(t.new_unit_code ?? "")} />
            <UnitName unit={t.current_unit ?? { code: t.new_unit_code }} />
            {t.resolution_hint ? <span className="a-sub"> — {t.resolution_hint}</span> : null}
          </label>
        ))}
      </fieldset>
      <ReasonField label="Căn cứ xác định" value={note} onChange={setNote} hint={`Tối thiểu ${NOTE_MIN} ký tự, ví dụ số tờ bản đồ và ranh giới mới.`} />
    </FormDialog>
  );
}

function OneToMany({ groups, onDone }: { groups: ReturnType<typeof oneToManyGroups>; onDone: (m: string) => void }) {
  const can = useCan();
  const [pick, setPick] = useState(0);
  const [confirming, setConfirming] = useState<ResolutionParcel | null>(null);
  const q = useQuery({
    queryKey: ["admin", "address-resolution", "needs_manual"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/parcels/address-resolution", { params: { query: { address_resolution_status: "needs_manual", page_size: 50 } } })),
  });
  const g = groups[pick];
  return (
    <Panel title={g ? `Ca ánh xạ một–nhiều — ${g.label}` : "Ca ánh xạ một–nhiều"} id="am-one-many" aside={<Badge tone="w">{formatInt(groups.length)} đơn vị cũ</Badge>}>
      <div className="a-pad a-stack">
        {groups.length === 0 ? (
          <p className="a-hint">Không còn ca một–nhiều nào chờ xử lý.</p>
        ) : (
          <>
            {groups.length > 1 ? (
              <select className="field__control" aria-label="Chọn đơn vị cũ" value={pick} onChange={(e) => setPick(Number(e.target.value))}>
                {groups.map((x, i) => (
                  <option key={x.oldCode} value={i}>{x.label}</option>
                ))}
              </select>
            ) : null}
            <p className="a-hint">
              Địa bàn cũ tách vào nhiều đơn vị hiện hành. Không thể xác định bằng tên địa chỉ ghi trên Giấy chứng nhận, phải xác định theo tờ bản đồ và số
              thửa. Hệ thống không tự gán.
            </p>
            <ul className="a-list">
              {g?.targets.map((t) => (
                <li key={t.id} className="cd a-pad">
                  <p className="a-setting__name"><UnitName unit={t.current_unit ?? { code: t.new_unit_code }} /></p>
                  <p className="a-sub">{t.resolution_hint ?? "Chưa có gợi ý theo tờ bản đồ"}</p>
                </li>
              ))}
            </ul>
            <QueryBlock query={q} blockName="Thửa chờ xác định" isEmpty={(d) => d.data.items.length === 0} empty={{ title: "Không còn thửa nào chờ xác định", reason: "Mọi thửa của ca này đã được cán bộ xác nhận." }}>
              {(d) => (
                <DataTable
                  caption="Thửa chờ xác định theo tờ bản đồ"
                  rows={d.data.items as ResolutionParcel[]}
                  rowKey={(p) => p.id}
                  totalItems={d.meta?.total_items}
                  unitLabel="thửa"
                  empty={{ title: "", reason: "" }}
                  columns={[
                    { key: "c", header: "Thửa", render: (p) => <span className="mono">{p.parcel_code}</span> },
                    { key: "s", header: "Tờ / số thửa", render: (p) => <span className="tn">{p.map_sheet_no ?? "—"} / {p.parcel_no ?? "—"}</span> },
                    { key: "a", header: "Địa chỉ trên GCN", render: (p) => p.legacy_address_text ?? "—" },
                    {
                      key: "x",
                      header: "Thao tác",
                      render: (p) =>
                        can("parcel.admin_unit.resolve") && g ? (
                          <Button variant="secondary" size="sm" onClick={() => setConfirming(p)}>Gán theo tờ bản đồ</Button>
                        ) : (
                          "—"
                        ),
                    },
                  ]}
                />
              )}
            </QueryBlock>
            <p className="a-sub">Bản ghi trên phần bản đồ bị ranh giới mới cắt qua chuyển chi nhánh xác định từng thửa; sàn không tự gán và không sửa bản ghi địa chính.</p>
          </>
        )}
      </div>
      {confirming && g ? (
        <ConfirmDialog
          parcel={confirming}
          targets={g.targets}
          onClose={() => setConfirming(null)}
          onDone={(m) => {
            setConfirming(null);
            onDone(m);
          }}
        />
      ) : null}
    </Panel>
  );
}

function ResolveLookup() {
  const [q, setQ] = useState("");
  const [date, setDate] = useState("");
  const m = useMutation({
    mutationFn: () => unwrap(api.landParcel.GET("/admin/admin-units/mappings/resolve", { params: { query: { q: q.trim(), ...(date ? { document_date: date } : {}) } } })),
  });
  function submit(e: FormEvent) {
    e.preventDefault();
    if (q.trim()) m.mutate();
  }
  const res = m.data?.data;
  return (
    <Panel title="Tra địa chỉ cũ" id="am-resolve" mock={false}>
      <form className="a-pad a-stack" onSubmit={submit} aria-label="Tra địa chỉ cũ">
        <label className="field">
          <span className="field__label">Địa chỉ hoặc tên đơn vị cũ trên giấy tờ</span>
          <input className="field__control" value={q} onChange={(e) => setQ(e.target.value)} />
        </label>
        <label className="field">
          <span className="field__label">Ngày cấp Giấy chứng nhận</span>
          <input type="date" className="field__control" value={date} onChange={(e) => setDate(e.target.value)} />
        </label>
        <Button type="submit" size="sm" variant="secondary" disabled={!q.trim() || m.isPending}>{m.isPending ? "Đang tra…" : "Tra cứu"}</Button>
        {m.isError ? <p className="field__error" role="alert">{errorMessage(m.error)}</p> : null}
        {res ? (
          (res.candidates ?? []).length === 0 ? (
            <p className="a-hint">Không tìm thấy đơn vị hiện hành ứng viên.</p>
          ) : (
            <ul className="a-list" aria-label="Đơn vị hiện hành ứng viên">
              {(res.candidates ?? []).map((c) => (
                <li key={c.mapping_id} className="a-row-between">
                  <UnitName unit={c.current_unit} />
                  <Badge tone={CONFIDENCE_VIEW[c.confidence ?? "needs_officer_confirmation"].tone}>{CONFIDENCE_VIEW[c.confidence ?? "needs_officer_confirmation"].label}</Badge>
                </li>
              ))}
              {res.requires_officer_confirmation ? <li className="a-text-w">Nhiều ứng viên: cán bộ phải chọn theo tờ bản đồ và số thửa.</li> : null}
            </ul>
          )
        ) : null}
      </form>
    </Panel>
  );
}

function Versions() {
  const q = useQuery({
    queryKey: ["admin", "admin-units", "versions"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/admin-units/versions", { params: { query: { page: 1, page_size: 100 } } })),
  });
  type V = Lp["schemas"]["AdminUnitAdmin"];
  return (
    <Panel title="Lịch sử phiên bản danh mục" id="am-versions">
      <QueryBlock query={q} blockName="Phiên bản danh mục">
        {(d) => (
          <DataTable
            caption="Danh mục theo phiên bản"
            rows={(d.data ?? []) as unknown as V[]}
            rowKey={(u) => `${u.code}-${u.valid_from}`}
            totalItems={d.meta?.total_items}
            unitLabel="đơn vị"
            empty={{ title: "Chưa có phiên bản danh mục", reason: "Danh mục chưa được nạp." }}
            columns={[
              { key: "c", header: "Mã", render: (u) => <span className="mono">{u.code}</span> },
              { key: "n", header: "Tên", render: (u) => u.name },
              { key: "s", header: "Trạng thái", render: (u) => (u.status === "active" ? <Badge tone="ok">Đang hiệu lực</Badge> : <Badge tone="m">Đã sắp xếp</Badge>) },
              { key: "f", header: "Hiệu lực từ", render: (u) => <span className="tn">{formatDate(u.valid_from)}</span> },
              { key: "t", header: "Hiệu lực đến", render: (u) => <span className="tn">{formatDate(u.valid_to)}</span> },
              { key: "b", header: "Căn cứ", render: (u) => u.legal_basis ?? "—" },
            ]}
          />
        )}
      </QueryBlock>
    </Panel>
  );
}

/** A-13 Bản đồ chuyển đổi địa chỉ hành chính — theo AddressMapping.dc.html. Không có cấp huyện; danh mục có phiên bản. */
export function AddressMappingPage() {
  const can = useCan();
  const units = useOfficerAdminUnits();
  const maps = useQuery({ queryKey: ["admin", "admin-units", "mappings"], queryFn: fetchAllMappings });
  const res = useQuery({
    queryKey: ["admin", "address-resolution", "counts"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/parcels/address-resolution", { params: { query: { page_size: 1 } } })),
  });
  const [prov, setProv] = useState("");
  const [conf, setConf] = useState<"" | Confidence>("");
  const [showVersions, setShowVersions] = useState(false);
  const [flash, setFlash] = useState<string | null>(null);
  const c = res.data?.data?.count_by_status;
  const sum = c ? Object.values(c).reduce((a, n) => a + n, 0) : null;
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Tra địa chỉ ghi trên Giấy chứng nhận cấp trước 01/7/2025 ra phường, xã hiện hành. Ánh xạ đọc theo ngày cấp giấy.</p>}
        actions={
          <>
            <Button variant="secondary" size="sm" aria-expanded={showVersions} onClick={() => setShowVersions((v) => !v)}>Lịch sử phiên bản danh mục</Button>
            {/* CẦN CHỐT: CC-235 — chưa có report_code kết xuất bảng ánh xạ; đề xuất đang áp (QT-RP7): ẩn nút kết xuất. */}
            {can("admin_unit_mapping.import") ? <DisabledAction label="Nhập phiên bản ánh xạ" reason="Chưa dựng bước nhập tệp danh mục theo lô trên giao diện." /> : null}
          </>
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <StatRow
        label="Số liệu đối chiếu địa chỉ"
        items={[
          { label: "Bản ghi địa chỉ cũ", value: formatInt(sum), note: "Địa chỉ ghi trên GCN cấp trước 01/7/2025" },
          { label: "Đã khớp tự động", value: formatInt(c ? (c.auto_matched ?? 0) : null) },
          { label: "Cần cán bộ xử lý", value: formatInt(c ? (c.needs_manual ?? 0) + (c.unresolved ?? 0) : null), tone: "w" },
          { label: "Đơn vị cũ tách nhiều nơi", value: formatInt(maps.data ? oneToManyGroups(maps.data.rows).length : null), note: "Phải xác định theo tờ bản đồ và số thửa" },
        ]}
      />
      {showVersions ? <Versions /> : null}
      <QueryBlock query={maps} blockName="Bảng ánh xạ đơn vị hành chính" forbiddenWhat="xem bản đồ chuyển đổi địa chỉ">
        {(d) => {
          const rows = d.rows.filter((m) => (!prov || m.legacy_province_code === prov) && (!conf || m.confidence === conf));
          return (
            <div className="a-cases">
              <div className="a-stack">
                <Panel title="Bảng ánh xạ đơn vị hành chính" id="am-table">
                  <div className="a-filters">
                    <select className="field__control" aria-label="Lọc theo địa bàn hợp nhất" value={prov} onChange={(e) => setProv(e.target.value)}>
                      <option value="">Mọi địa bàn hợp nhất</option>
                      {legacyProvinceOptions().map((p) => (
                        <option key={p.code} value={p.code}>{p.name}</option>
                      ))}
                    </select>
                    <select className="field__control" aria-label="Lọc theo trạng thái đối chiếu" value={conf} onChange={(e) => setConf(e.target.value as "" | Confidence)}>
                      <option value="">Mọi trạng thái</option>
                      {(Object.keys(CONFIDENCE_VIEW) as Confidence[]).map((k) => (
                        <option key={k} value={k}>{CONFIDENCE_VIEW[k].label}</option>
                      ))}
                    </select>
                  </div>
                  <DataTable
                    caption="Bảng ánh xạ đơn vị hành chính"
                    rows={rows}
                    rowKey={(m) => m.id ?? `${m.old_unit_code}-${m.new_unit_code}`}
                    totalItems={d.total ?? undefined}
                    unitLabel="bản ánh xạ"
                    empty={{ title: "Không có bản ánh xạ nào khớp bộ lọc", reason: "Đổi địa bàn hoặc trạng thái đối chiếu." }}
                    columns={[
                      {
                        key: "o",
                        header: "Đơn vị hành chính cũ",
                        render: (m) => (
                          <span className="a-cell2">
                            <strong>{m.legacy_address_text ?? m.old_unit_code}</strong>
                            <span className="a-cell2__sub tn">{m.old_unit_code} · {legacyProvinceName(m.legacy_province_code)}</span>
                          </span>
                        ),
                      },
                      { key: "n", header: "Phường, xã hiện hành", render: (m) => <UnitName unit={m.current_unit ?? { code: m.new_unit_code }} /> },
                      { key: "k", header: "Kiểu ánh xạ", render: (m) => KIND_LABEL[mappingKind(m, d.rows)] },
                      { key: "e", header: "Hiệu lực", render: (m) => <span className="tn">{formatDate(m.effective_date ?? m.effective_from)}</span> },
                      { key: "s", header: "Trạng thái", render: (m) => (m.confidence ? <Badge tone={CONFIDENCE_VIEW[m.confidence].tone}>{CONFIDENCE_VIEW[m.confidence].label}</Badge> : "—") },
                    ]}
                  />
                </Panel>
                <OneToMany groups={oneToManyGroups(d.rows)} onDone={setFlash} />
              </div>
              <aside className="a-cases__side">
                <Panel title="Địa bàn hợp nhất từ 01/7/2025" id="am-legacy">
                  <ul className="a-list a-pad">
                    {legacyProvinceOptions().map((p) => (
                      <li key={p.code} className="a-row-between">
                        <span>{p.name}</span>
                        <span className="tn a-sub">{formatInt(new Set(d.rows.filter((m) => m.legacy_province_code === p.code).map((m) => m.old_unit_code)).size)} đơn vị cấp xã cũ</span>
                      </li>
                    ))}
                  </ul>
                </Panel>
                <Panel title="Căn cứ áp dụng" id="am-basis">
                  <div className="a-pad a-stack">
                    <p className="lb">Phiên bản danh mục đang áp dụng</p>
                    <p className="a-setting__name">NQ 1668/NQ-UBTVQH15 · hiệu lực 01/7/2025</p>
                    {units.data ? (
                      <dl className="a-kv a-kv--grid3">
                        <div><dt>Phường</dt><dd className="tn a-kv__big">{formatInt(units.data.data.filter((u) => u.level === "ward").length)}</dd></div>
                        <div><dt>Xã</dt><dd className="tn a-kv__big">{formatInt(units.data.data.filter((u) => u.level === "commune").length)}</dd></div>
                        <div><dt>Đơn vị cấp xã cũ</dt><dd className="tn a-kv__big">{formatInt(new Set(d.rows.map((m) => m.old_unit_code)).size)}</dd></div>
                      </dl>
                    ) : null}
                    <ul className="a-list a-hint">
                      <li>Không sửa bản ghi đơn vị hành chính. Mỗi bản ghi có hiệu lực từ và hiệu lực đến; đơn vị cũ được giữ lại để tra cứu.</li>
                      <li>Giấy chứng nhận đã cấp giữ nguyên văn địa chỉ gốc. Sàn chỉ gắn thêm ánh xạ sang đơn vị hiện hành.</li>
                      <li>Mọi thao tác gán và xác nhận ánh xạ đều vào nhật ký kiểm toán kèm cán bộ thực hiện.</li>
                      <li>Khi tra cứu, hệ thống đọc ánh xạ theo ngày cấp Giấy chứng nhận, không theo ngày tra cứu.</li>
                    </ul>
                  </div>
                </Panel>
                <ResolveLookup />
                <Panel title="Trỏ sang màn khác" id="am-links" mock={false}>
                  <ul className="a-list a-pad">
                    <li><Link className="a-link" href="/admin/tich-hop#hang-doi">Tích hợp hệ thống — hàng đợi lỗi đồng bộ →</Link></li>
                    <li><Link className="a-link" href="/admin/chat-luong-du-lieu">Chất lượng dữ liệu địa chính →</Link></li>
                    {can("config.admin_unit") ? <li><Link className="a-link" href="/admin/cai-dat">Cài đặt — danh mục hành chính →</Link></li> : null}
                  </ul>
                </Panel>
              </aside>
            </div>
          );
        }}
      </QueryBlock>
    </>
  );
}
