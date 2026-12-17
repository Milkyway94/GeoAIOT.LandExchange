// Chờ các lời gọi API giả lập (chuỗi promise của MSW getResponse) chạy xong bên trong act().
export async function flush(ms = 50): Promise<void> {
  await new Promise((r) => setTimeout(r, ms));
}
