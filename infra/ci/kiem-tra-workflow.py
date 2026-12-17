#!/usr/bin/env python3
"""Kiểm tĩnh các workflow GitHub Actions trong .github/workflows/.

Không thay actionlint; kiểm YAML đọc được và cấu trúc tối thiểu: tên workflow, khoá "on", ít nhất một
job, mã job hợp lệ, mỗi job có runs-on hoặc uses, mỗi step có run hoặc uses. Cần PyYAML; khi máy
thiếu gói, `make workflows-check` chạy tệp này trong Docker.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path
from typing import Any

import yaml

ROOT = Path(__file__).resolve().parents[2]
DIR = ROOT / ".github" / "workflows"
JOB_ID = re.compile(r"^[A-Za-z_][A-Za-z0-9_-]*$")


def kiem_workflow(data: Any, path: Path) -> list[str]:
    loi: list[str] = []
    if not isinstance(data, dict):
        return [f"{path.name}: nội dung phải là ánh xạ"]

    name = data.get("name")
    if not isinstance(name, str) or not name.strip():
        loi.append(f"{path.name}: thiếu 'name'")

    # PyYAML theo YAML 1.1 đọc khoá `on` thành boolean True.
    if "on" not in data and True not in data:
        loi.append(f"{path.name}: thiếu 'on'")

    jobs = data.get("jobs")
    if not isinstance(jobs, dict) or not jobs:
        loi.append(f"{path.name}: thiếu 'jobs' hoặc rỗng")
        return loi

    for job_id, job in jobs.items():
        if not isinstance(job_id, str) or not JOB_ID.match(job_id):
            loi.append(f"{path.name}: mã job không hợp lệ: {job_id!r}")
            continue
        if not isinstance(job, dict):
            loi.append(f"{path.name}: job {job_id} không phải ánh xạ")
            continue
        if "runs-on" not in job and "uses" not in job:
            loi.append(f"{path.name}: job {job_id} thiếu 'runs-on' hoặc 'uses'")
        steps = job.get("steps")
        if steps is None:
            if "runs-on" in job:
                loi.append(f"{path.name}: job {job_id} thiếu 'steps'")
            continue
        if not isinstance(steps, list) or not steps:
            loi.append(f"{path.name}: job {job_id} có 'steps' rỗng hoặc sai kiểu")
            continue
        for i, step in enumerate(steps, start=1):
            if not isinstance(step, dict):
                loi.append(f"{path.name}: job {job_id} step {i} không phải ánh xạ")
                continue
            co_run = isinstance(step.get("run"), str) and bool(step["run"].strip())
            co_uses = isinstance(step.get("uses"), str) and bool(step["uses"].strip())
            if not co_run and not co_uses:
                loi.append(f"{path.name}: job {job_id} step {i} thiếu 'run' hoặc 'uses'")
    return loi


def main() -> int:
    files = sorted([*DIR.glob("*.yml"), *DIR.glob("*.yaml")])
    if not files:
        print(f"Không có workflow nào trong {DIR}", file=sys.stderr)
        return 1
    loi: list[str] = []
    for path in files:
        try:
            data = yaml.safe_load(path.read_text(encoding="utf-8"))
        except yaml.YAMLError as exc:
            loi.append(f"{path.name}: YAML lỗi: {exc}")
            continue
        loi.extend(kiem_workflow(data, path))
    if loi:
        for d in loi:
            print(f"LỖI {d}", file=sys.stderr)
        return 1
    print(f"Kiểm workflow: {len(files)} tệp hợp lệ.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
