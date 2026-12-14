import { Badge, Button } from "@/design";
import { ARTICLE55_LABELS, article55ResultView } from "@/design/status/article55";
import { formatDateTime } from "@/lib/format";
import type { ConcludeTarget } from "../verify/ConcludeDialog";
import { article55Score, needsConclusion, orderedConditions, type ManualConclusion, type SupplementaryCheck, type VerificationCheck } from "./decisions";
import { DATA_SOURCE_LABEL } from "./labels";

interface Article55PanelProps {
  conditions: readonly VerificationCheck[] | undefined;
  supplementary: readonly SupplementaryCheck[] | undefined;
  /** Có thì dòng còn chờ hiện nút "Kết luận" (UI-04 ở cổng quản trị, A-04; người có case.eligibility.decide). */
  onConclude?: (target: ConcludeTarget) => void;
  /** Kết luận kiểm bổ sung thứ năm đã lưu ở trình duyệt, gửi cùng quyết định duyệt. */
  suppDraft?: ManualConclusion | null;
}

function ConcludeButton({ label, onClick }: { label: string; onClick: () => void }) {
  return (
    <Button variant="secondary" size="sm" onClick={onClick} aria-label={label}>
      Kết luận
    </Button>
  );
}

function SourceLine({ source, reference, note, at }: { source?: string; reference?: string | null; note?: string | null; at?: string | null }) {
  const parts = [reference, note].filter(Boolean).join(" · ");
  return (
    <p className="a55__src">
      {source ? <span>{source}</span> : null}
      {parts ? <span>{source ? " · " : ""}{parts}</span> : null}
      {at ? <span className="tn"> · {formatDateTime(at)}</span> : null}
    </p>
  );
}

/**
 * Khối kiểm Điều 55 (UI-04): đúng bốn khoản, đếm trên 4; kiểm bổ sung "Không bị hạn chế quyền"
 * tách thành khối riêng, không cộng vào số đạt, không được dẫn làm khoản của Điều 55.
 */
export function Article55Panel({ conditions, supplementary, onConclude, suppDraft = null }: Article55PanelProps) {
  const score = article55Score(conditions);
  const draftOf = (s: SupplementaryCheck): ManualConclusion | null => (s.result !== "pass" ? suppDraft : null);
  return (
    <div className="a55">
      <div className="a55__head">
        <h3 className="a55__title">Bốn khoản của Điều 55 Luật Kinh doanh bất động sản 2023</h3>
        <Badge tone={score.passed === score.total ? "ok" : "w"}>
          {score.passed}/{score.total} đạt
        </Badge>
      </div>
      <ol className="a55__list">
        {orderedConditions(conditions).map(({ code, clause, check }) => {
          const view = article55ResultView(check?.result);
          return (
            <li key={code} className={`a55__row a55__row--${check?.result ?? "none"}`}>
              <div>
                <p className="a55__name">
                  {clause}. {ARTICLE55_LABELS[code]}
                </p>
                <SourceLine
                  source={check?.data_source ? DATA_SOURCE_LABEL[check.data_source] : undefined}
                  reference={check?.source_reference}
                  note={check?.evidence_note}
                  at={check?.checked_at}
                />
              </div>
              <span className="a55__end">
                <Badge tone={view.tone}>{view.label}</Badge>
                {onConclude && needsConclusion(check?.result) ? (
                  <ConcludeButton
                    label={`Kết luận khoản ${clause} Điều 55`}
                    onClick={() => onConclude({ kind: "condition", code, clause, dataSource: check?.data_source })}
                  />
                ) : null}
              </span>
            </li>
          );
        })}
      </ol>
      <div className="a55__supp" aria-label="Kiểm bổ sung, không thuộc Điều 55">
        <div className="a55__head">
          <div>
            <h3 className="a55__title">Kiểm bổ sung — không thuộc Điều 55</h3>
            <p className="a55__src">Sàn tự thêm, không được dẫn làm khoản của Điều 55 trong văn bản từ chối</p>
          </div>
        </div>
        {(supplementary ?? []).length === 0 ? (
          <p className="a55__src">Chưa có kết quả kiểm bổ sung cho hồ sơ này.</p>
        ) : (
          <ul className="a55__list">
            {(supplementary ?? []).map((s) => {
              const view = article55ResultView(s.result);
              return (
                <li key={s.check_code} className={`a55__row a55__row--${s.result ?? "none"}`}>
                  <div>
                    <p className="a55__name">5. Không bị hạn chế quyền</p>
                    <SourceLine
                      source={s.data_source ? DATA_SOURCE_LABEL[s.data_source] : undefined}
                      reference={s.source_reference}
                      note={s.evidence_note}
                      at={s.checked_at}
                    />
                    {s.legal_clause ? <p className="a55__src">Căn cứ: {s.legal_clause}</p> : null}
                    {draftOf(s) ? (
                      <p className="a55__src">
                        Kết luận của bạn: <strong>{draftOf(s)?.result === "pass" ? "Đạt" : "Không đạt"}</strong> · {draftOf(s)?.sourceReference} — gửi
                        và ký số cùng quyết định duyệt.
                      </p>
                    ) : null}
                  </div>
                  <span className="a55__end">
                    <Badge tone={view.tone}>{view.label}</Badge>
                    {onConclude && s.result !== "pass" ? (
                      <ConcludeButton
                        label="Kết luận kiểm bổ sung Không bị hạn chế quyền"
                        onClick={() => onConclude({ kind: "supplementary", dataSource: s.data_source, draft: suppDraft })}
                      />
                    ) : null}
                  </span>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </div>
  );
}
