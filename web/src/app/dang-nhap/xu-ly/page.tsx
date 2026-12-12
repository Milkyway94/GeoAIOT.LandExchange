import { LoginCallback } from "@/features/citizen/session/LoginCallback";
import { LoginPage } from "@/features/login/LoginPage";

export const metadata = { title: "Đăng nhập" };

/** Bước quay về từ VNeID qua realm công dân của Keycloak (C-05, docs/04 mục 2.1). */
export default function Page() {
  return (
    <LoginPage>
      <LoginCallback />
    </LoginPage>
  );
}
