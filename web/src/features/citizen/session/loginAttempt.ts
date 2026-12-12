// Một lượt đăng nhập VNeID đang dở (giữa authorize-url và callback), giữ trong sessionStorage của thẻ trình duyệt.
// Chỉ chứa state và đường quay lại; không chứa token.

const KEY = "san_vneid_login";

export interface LoginAttempt {
  state: string;
  returnTo: string;
}

export function rememberLoginAttempt(attempt: LoginAttempt): void {
  try {
    window.sessionStorage.setItem(KEY, JSON.stringify(attempt));
  } catch {
    // Trình duyệt chặn sessionStorage: bước quay về sẽ báo không khớp state và mời đăng nhập lại.
  }
}

/** Xoá lượt đăng nhập đã lưu: gọi khi bước quay về đã có kết quả (thành công hoặc lỗi). */
export function clearLoginAttempt(): void {
  try {
    window.sessionStorage.removeItem(KEY);
  } catch {
    // Không xoá được thì lượt sau vẫn so state với giá trị mới ghi đè.
  }
}

/**
 * Đọc lượt đăng nhập đã lưu, chưa xoá: trang có thể nạp lại giữa chừng (ví dụ máy chủ phát triển biên dịch xong
 * route) mà bước quay về chưa chạy xong. Xoá bằng clearLoginAttempt khi đã có kết quả.
 */
export function readLoginAttempt(): LoginAttempt | null {
  try {
    const raw = window.sessionStorage.getItem(KEY);
    if (!raw) return null;
    const v: unknown = JSON.parse(raw);
    if (typeof v !== "object" || v === null) return null;
    const { state, returnTo } = v as { state?: unknown; returnTo?: unknown };
    return typeof state === "string" && typeof returnTo === "string" ? { state, returnTo } : null;
  } catch {
    return null;
  }
}
