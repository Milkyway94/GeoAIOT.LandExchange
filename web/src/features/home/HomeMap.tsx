"use client";

import { useEffect, useRef, useState } from "react";
import { X } from "lucide-react";
import { formatArea } from "@/lib/format";
import { localityText } from "@/lib/locality";
import { CotoMap, type CotoMapFocus } from "@/features/public/map/CotoMap";
import { colorOf, loadCotoParcels, type CotoParcel } from "@/features/public/map/cotoParcels";

interface ParcelDetail {
  address_text?: string | null;
  land_type?: { name?: string | null };
  area_m2?: number | null;
}

interface SelectedParcel {
  parcel: CotoParcel;
  detail: ParcelDetail | null;
}

const HINT = "Bấm vào một thửa trên bản đồ để xem thông tin. Kéo để di chuyển, dùng nút + / − hoặc cuộn để thu phóng.";

/**
 * Bản đồ tương tác thửa đất Cô Tô trên trang chủ (phong cách CoTo-GIS.html):
 * vẽ 7.967 thửa từ /data/coto-parcels.json (dữ liệu đã cập nhật TTC), bấm vào thửa tô sáng và
 * hiện thông tin; gọi thêm /api/v1/parcels/{mã} để lấy tên loại đất theo danh mục và địa chỉ mới nhất.
 */
export function HomeMap() {
  const [parcels, setParcels] = useState<CotoParcel[] | null>(null);
  const [status, setStatus] = useState<"loading" | "ready" | "failed">("loading");
  const [selected, setSelected] = useState<SelectedParcel | null>(null);
  const [focus, setFocus] = useState<CotoMapFocus | null>(null);
  const [note, setNote] = useState<string>(HINT);
  const reqRef = useRef(0);
  const focusSeq = useRef(0);
  const t = localityText();

  useEffect(() => {
    let alive = true;
    loadCotoParcels()
      .then((rows) => {
        if (alive) setParcels(rows);
      })
      .catch(() => {
        if (alive) setStatus("failed");
      });
    return () => {
      alive = false;
    };
  }, []);

  function handleSelect(id: number | null): void {
    const reqId = ++reqRef.current;
    if (id === null || !parcels) {
      setSelected(null);
      setNote("Không có thửa đất tại vị trí vừa bấm. Hãy bấm vào vùng màu của một thửa.");
      return;
    }
    const parcel = parcels.find((p) => p.id === id);
    if (!parcel) return;
    setSelected({ parcel, detail: null });
    setNote("");
    fetch(`/api/v1/parcels/${encodeURIComponent(parcel.parcelCode)}`)
      .then((r) => (r.ok ? r.json() : null))
      .then((body: { data?: ParcelDetail } | null) => {
        if (reqId !== reqRef.current) return;
        setSelected((prev) => (prev && prev.parcel.id === id ? { ...prev, detail: body?.data ?? null } : prev));
      })
      .catch(() => undefined);
  }

  function closeInfo(): void {
    reqRef.current += 1;
    setSelected(null);
    setNote(HINT);
  }

  function zoomToSelected(): void {
    if (!selected) return;
    focusSeq.current += 1;
    setFocus({ id: selected.parcel.id, seq: focusSeq.current });
  }

  const p = selected?.parcel ?? null;
  const detail = selected?.detail ?? null;
  return (
    <div className="h-home-map" role="region" aria-label={`Bản đồ thửa đất ${t.locality || "Cô Tô"}`}>
      {/* Ảnh tĩnh cùng dữ liệu hiện trong lúc tải bản đồ (hoặc khi trình duyệt không dựng được WebGL). */}
      {/* eslint-disable-next-line @next/next/no-img-element -- ảnh tĩnh nội bộ, không cần bộ tối ưu ảnh */}
      <img
        className={`h-home-map__poster${parcels && status === "ready" ? " is-hidden" : ""}`}
        src="/images/trang-chu-ban-do-co-to.png"
        alt=""
        aria-hidden="true"
      />
      {parcels ? (
        <CotoMap
          parcels={parcels}
          selectedId={p?.id ?? null}
          onSelect={handleSelect}
          focus={focus}
          onStatus={setStatus}
          ariaLabel={`Bản đồ thửa đất ${t.locality || "Cô Tô"}`}
          className="coto-map--home"
        />
      ) : null}
      <div className="h-home-map__top">
        <span className="h-home-map__chip">
          <span className="h-home-map__dot" aria-hidden="true" />
          Bản đồ thửa đất {t.locality || "Cô Tô"}
        </span>
      </div>
      {status === "failed" ? (
        <div className="h-home-map__fallback" role="status">
          Trình duyệt không hiển thị được bản đồ tương tác. Mở <a href="/ban-do">bản đồ đất đai</a> để xem đầy đủ.
        </div>
      ) : null}
      <div className={`h-home-map__info${p ? " is-open" : ""}`} aria-live="polite">
        {p ? (
          <>
            <button type="button" className="h-home-map__close" onClick={closeInfo} aria-label="Đóng thông tin thửa">
              <X size={16} aria-hidden="true" />
            </button>
            <div className="h-home-map__eyebrow">THÔNG TIN THỬA ĐẤT</div>
            <h3 className="h-home-map__title">
              Tờ {p.sheet || "—"} · Thửa {p.no || "—"}
            </h3>
            <div className="h-home-map__row">
              <span className="h-home-map__tag" style={{ background: colorOf(p.rawType) }}>
                {p.rawType}
              </span>
              <span className="h-home-map__area tn">{formatArea(p.area ?? detail?.area_m2)}</span>
            </div>
            <dl className="h-home-map__facts">
              <div>
                <dt>Mã thửa</dt>
                <dd>{p.mapNo || "—"}</dd>
              </div>
              <div>
                <dt>TT đăng ký</dt>
                <dd>{p.ttdk || "—"}</dd>
              </div>
              {detail?.land_type?.name ? (
                <div>
                  <dt>Loại đất</dt>
                  <dd>{detail.land_type.name}</dd>
                </div>
              ) : null}
              {detail?.address_text || p.address ? (
                <div className="h-home-map__wide">
                  <dt>Địa chỉ</dt>
                  <dd>{detail?.address_text || p.address}</dd>
                </div>
              ) : null}
            </dl>
            <div className="h-home-map__actions">
              <button type="button" className="h-home-map__btn" onClick={zoomToSelected}>
                Phóng tới thửa
              </button>
              <a className="h-home-map__link" href="/ban-do">
                Mở bản đồ đất đai →
              </a>
            </div>
          </>
        ) : (
          <p className="h-home-map__note">{note}</p>
        )}
      </div>
    </div>
  );
}
