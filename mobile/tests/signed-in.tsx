// Bọc màn cần đăng nhập: gọi luồng VNeID giả lập (mã "gia-lap") trước khi hiện màn.
import { useEffect, useState, type ReactElement, type ReactNode } from "react";
import { Text } from "react-native";
import { useSession } from "@/features/session/SessionProvider";
import { act } from "@testing-library/react-native";
import { flush } from "./flush";
import { renderScreen } from "./render";

function AutoLogin({ children }: { children: ReactNode }) {
  const { signedIn, login } = useSession();
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!signedIn) login().catch((e: unknown) => setError(String(e)));
  }, [signedIn, login]);
  if (error) return <Text>{error}</Text>;
  return signedIn ? <>{children}</> : <Text>đang đăng nhập</Text>;
}

export async function renderSignedIn(ui: ReactElement) {
  const r = await renderScreen(<AutoLogin>{ui}</AutoLogin>);
  // Để luồng đăng nhập giả lập và lượt tải đầu tiên chạy xong trong act().
  await act(async () => {
    await flush(150);
  });
  return r;
}
