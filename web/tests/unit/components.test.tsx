import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import {
  Badge,
  Button,
  CaseStateBadge,
  DataTable,
  EmptyState,
  ErrorState,
  ForbiddenState,
  LoadingState,
  TextField,
  WipBlock,
  WipInline,
  WIP_SCOPE_TEXT,
} from "@/design";

describe("Button", () => {
  it("dùng class chính hoặc phụ và gọi onClick", async () => {
    const onClick = vi.fn();
    render(
      <Button variant="secondary" size="sm" onClick={onClick}>
        Thử lại
      </Button>,
    );
    const btn = screen.getByRole("button", { name: "Thử lại" });
    expect(btn).toHaveClass("btn", "btn--secondary", "btn--sm");
    expect(btn).toHaveAttribute("type", "button");
    await userEvent.click(btn);
    expect(onClick).toHaveBeenCalledOnce();
  });
});

describe("TextField", () => {
  it("gắn nhãn với ô, đánh dấu bắt buộc bằng chữ, gắn lỗi qua aria-describedby", () => {
    render(<TextField id="so-thua" label="Số thửa" required error="Nhập số thửa gồm chữ số" hint="Ghi trên Giấy chứng nhận" />);
    const input = screen.getByLabelText(/Số thửa/);
    expect(screen.getByText("(bắt buộc)")).toBeInTheDocument();
    expect(input).toHaveAttribute("aria-invalid", "true");
    expect(input.getAttribute("aria-describedby")).toBe("so-thua-hint so-thua-error");
    expect(screen.getByRole("alert")).toHaveTextContent("Nhập số thửa gồm chữ số");
  });
});

describe("Badge và CaseStateBadge", () => {
  it("nhãn luôn có chữ và đúng sắc thái", () => {
    render(<Badge tone="ok">Ổn định</Badge>);
    expect(screen.getByText("Ổn định")).toHaveClass("bd", "bd-ok");
  });

  it("hiển thị nhãn theo case_state và case_type", () => {
    render(<CaseStateBadge state="published" caseType="mortgage" />);
    expect(screen.getByText("Đã duyệt, chờ công chứng")).toHaveClass("bd-ok");
  });
});

describe("Khối đang phát triển (8.7a)", () => {
  it("không có phần tử tương tác, có nhãn và đúng câu phạm vi", () => {
    const { container } = render(<WipBlock title="AI gợi ý tìm kiếm" description="Diễn giải câu tra cứu thành bộ lọc." />);
    expect(container.querySelector("button, a, input, select, textarea, [onclick]")).toBeNull();
    expect(container.querySelector(".wip")).not.toBeNull();
    expect(screen.getByText("Đang phát triển").closest(".bd")).toHaveClass("bd-n");
    expect(screen.getByText(WIP_SCOPE_TEXT)).toBeInTheDocument();
    expect(WIP_SCOPE_TEXT).toBe("Ngoài phạm vi giai đoạn 1.");
  });

  it("từ chối mô tả có con số", () => {
    expect(() => render(<WipBlock title="AI định giá" description="Chính xác 95% giá thị trường" />)).toThrow(/con số/);
  });

  it("biến thể trong dòng cũng không thao tác được", () => {
    const { container } = render(<WipInline title="AI định giá" />);
    expect(container.querySelector(".wip-in")).not.toBeNull();
    expect(container.querySelector("button, a")).toBeNull();
  });
});

describe("Trạng thái dùng chung", () => {
  it("đang tải có role status và nhãn cho trình đọc màn hình", () => {
    render(<LoadingState label="Đang tải tin rao bán" />);
    expect(screen.getByRole("status")).toHaveTextContent("Đang tải tin rao bán");
  });

  it("rỗng nêu không có dữ liệu và lý do", () => {
    render(<EmptyState title="Chưa có hồ sơ" reason="Bạn chưa nộp hồ sơ nào." />);
    expect(screen.getByText("Chưa có hồ sơ")).toBeInTheDocument();
    expect(screen.getByText("Bạn chưa nộp hồ sơ nào.")).toBeInTheDocument();
  });

  it("lỗi nêu tên khối và nút thử lại hoạt động", async () => {
    const onRetry = vi.fn();
    render(<ErrorState blockName="Thông báo" onRetry={onRetry} />);
    expect(screen.getByRole("alert")).toHaveTextContent("Không tải được khối “Thông báo”");
    await userEvent.click(screen.getByRole("button", { name: "Thử lại" }));
    expect(onRetry).toHaveBeenCalledOnce();
  });

  it("không có quyền nêu việc bị chặn", () => {
    render(<ForbiddenState what="xem danh sách hồ sơ giao dịch" />);
    expect(screen.getByRole("alert")).toHaveTextContent("Bạn không có quyền xem danh sách hồ sơ giao dịch");
  });
});

describe("DataTable", () => {
  const columns = [
    { key: "code", header: "Mã hồ sơ", render: (r: { code: string; area: number }) => r.code },
    { key: "area", header: "Diện tích", numeric: true, render: (r: { code: string; area: number }) => r.area },
  ];
  const empty = { title: "Không có hồ sơ", reason: "Bộ lọc không khớp hồ sơ nào." };

  it("hiển thị dòng, cột số căn phải và tổng số bản ghi", () => {
    render(
      <DataTable
        caption="Hồ sơ"
        columns={columns}
        rows={[{ code: "CT-01", area: 120 }]}
        rowKey={(r) => r.code}
        empty={empty}
        totalItems={2418}
        unitLabel="hồ sơ"
      />,
    );
    expect(screen.getByRole("columnheader", { name: "Diện tích" })).toHaveClass("num");
    expect(screen.getByText(/Hiển thị 1 \/ 2\.418 hồ sơ/)).toBeInTheDocument();
  });

  it("có trạng thái đang tải, lỗi và rỗng", () => {
    const { rerender } = render(
      <DataTable caption="Hồ sơ" columns={columns} rows={undefined} rowKey={(r) => r.code} empty={empty} isLoading />,
    );
    expect(screen.getByRole("status")).toBeInTheDocument();
    rerender(<DataTable caption="Hồ sơ" columns={columns} rows={undefined} rowKey={(r) => r.code} empty={empty} error="Lỗi máy chủ" />);
    expect(screen.getByRole("alert")).toHaveTextContent("Lỗi máy chủ");
    rerender(<DataTable caption="Hồ sơ" columns={columns} rows={[]} rowKey={(r) => r.code} empty={empty} />);
    expect(screen.getByText("Không có hồ sơ")).toBeInTheDocument();
  });
});
