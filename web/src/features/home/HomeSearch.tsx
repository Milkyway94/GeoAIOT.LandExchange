"use client";

import { Search } from "lucide-react";
import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { Button } from "@/design";

type SearchMode = "address" | "parcel" | "case";

const MODES: readonly { id: SearchMode; label: string; placeholder: string }[] = [
  { id: "address", label: "Địa chỉ", placeholder: "Nhập địa chỉ, tên phường, xã" },
  { id: "parcel", label: "Số tờ / thửa", placeholder: "Nhập số tờ bản đồ và số thửa, ví dụ tờ 12 thửa 345" },
  { id: "case", label: "Mã hồ sơ", placeholder: "Nhập mã hồ sơ giao dịch" },
];

/** Ô tra cứu trang chủ (C-01, Main.dc.html). Chuyển sang /tra-cuu kèm điều kiện; không tự lọc tại đây. */
export function HomeSearch() {
  const router = useRouter();
  const [mode, setMode] = useState<SearchMode>("address");
  const [q, setQ] = useState("");
  const current = MODES.find((m) => m.id === mode) ?? MODES[0]!;

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    const params = new URLSearchParams({ q: q.trim(), kieu: mode });
    router.push(`/tra-cuu?${params.toString()}`);
  }

  return (
    <section className="h-search" aria-labelledby="h-search-title">
      {/* Nền minh hoạ Cầu Cần Thơ và lớp phủ chuyển sắc — Main.dc.html (ảnh gốc trong artboard không kèm trong gói
          thiết kế, xem design/README.md; thay tệp SVG này bằng ảnh chính thức khi có). */}
      {/* eslint-disable-next-line @next/next/no-img-element -- tệp SVG tĩnh nội bộ, không cần bộ tối ưu ảnh */}
      <img
        className="h-search__bg"
        src="/images/trang-chu-cau-can-tho.svg"
        alt=""
        aria-hidden="true"
        width={1600}
        height={620}
      />
      <div className="h-search__veil" aria-hidden="true" />
      <div className="h-search__inner">
        <h1 id="h-search-title" className="c-page-title">
          Tra cứu thông tin đất đai
        </h1>
        <p className="h-search__lead">Tìm kiếm theo địa chỉ, số tờ bản đồ, số thửa đất hoặc mã hồ sơ giao dịch</p>
        <div className="h-tabs" role="tablist" aria-label="Cách tra cứu">
          {MODES.map((m) => (
            <button
              key={m.id}
              type="button"
              role="tab"
              aria-selected={mode === m.id}
              className={mode === m.id ? "tb on" : "tb"}
              onClick={() => setMode(m.id)}
            >
              {m.label}
            </button>
          ))}
        </div>
        <form className="h-search__row" role="search" onSubmit={handleSubmit}>
          <label htmlFor="h-search-q" className="sr-only">
            {current.label}
          </label>
          <input
            id="h-search-q"
            className="field__control h-search__input"
            type="text"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder={current.placeholder}
            autoComplete="off"
          />
          <Button type="submit" size="lg" icon={<Search size={17} aria-hidden="true" />}>
            Tìm kiếm
          </Button>
        </form>
      </div>
    </section>
  );
}
