#!/usr/bin/env python3
"""Đếm dòng ERROR trong kết quả chạy specs/kiem-thu-rang-buoc.sql, so với kỳ vọng.

Dùng: python3 -I .github/scripts/dem-loi-rang-buoc.py <tệp kết quả psql>
(chạy từ gốc kho).

Mỗi phép thử "BI CHAN" phải sinh đúng một ERROR; câu "THANH CONG" mà lỗi cũng
làm số đếm lệch. Nên số đếm phải BẰNG kỳ vọng, không chỉ không nhỏ hơn.

Nguồn số kỳ vọng, theo thứ tự:
1. Dấu máy đọc trong specs/kiem-thu-rang-buoc.md:  <!-- ci:so-loi-ky-vong=N -->
2. Biến môi trường SO_LOI_KY_VONG (đặt trong workflow).
Tài liệu hiện chưa có dấu (1), xem báo cáo T1.4 mục "Cần sửa hợp đồng". Khi
contract-owner thêm dấu, số trong tài liệu thắng và biến môi trường bị bỏ qua.
"""
import os
import re
import sys

MD = "specs/kiem-thu-rang-buoc.md"
MARK = re.compile(r"<!--\s*ci:so-loi-ky-vong\s*=\s*(\d+)\s*-->")
# psql đọc từ stdin in "ERROR:  ..."; đọc bằng -f in "psql:<tệp>:<dòng>: ERROR:  ...".
ERR = re.compile(r"^(?:psql:[^:]*:\d+:\s*)?ERROR:")
FATAL = re.compile(r"^(?:psql:[^:]*:\d+:\s*)?(?:FATAL|PANIC):|could not connect|connection to server")


def ky_vong():
    try:
        with open(MD, encoding="utf-8") as f:
            m = MARK.search(f.read())
        if m:
            return int(m.group(1)), MD
    except FileNotFoundError:
        pass
    env = os.environ.get("SO_LOI_KY_VONG", "").strip()
    if env.isdigit():
        return int(env), "biến SO_LOI_KY_VONG"
    print(f"[LOI] không có số kỳ vọng: thiếu dấu ci:so-loi-ky-vong trong {MD} và biến SO_LOI_KY_VONG")
    sys.exit(2)


def main():
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(2)
    with open(sys.argv[1], encoding="utf-8", errors="replace") as f:
        lines = f.read().splitlines()
    if not lines:
        print("[LOI] tệp kết quả rỗng: psql không chạy?")
        sys.exit(1)
    fatal = [line for line in lines if FATAL.search(line)]
    if fatal:
        print("[LOI] psql gặp lỗi kết nối hoặc lỗi nghiêm trọng:")
        print("\n".join(fatal))
        sys.exit(1)
    errors = [line for line in lines if ERR.match(line)]
    expected, src = ky_vong()
    for line in errors:
        print(f"  {line}")
    print(f"Số dòng ERROR: {len(errors)}; kỳ vọng {expected} (nguồn: {src})")
    if len(errors) != expected:
        print("[LOI] số dòng ERROR khác kỳ vọng: có phép thử BI CHAN không bị chặn, "
              "hoặc câu THANH CONG bị lỗi. Xem kết quả đầy đủ ở bước trước.")
        sys.exit(1)
    print("Đạt.")


if __name__ == "__main__":
    main()
