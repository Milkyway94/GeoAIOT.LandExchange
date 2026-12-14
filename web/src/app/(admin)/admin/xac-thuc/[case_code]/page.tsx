import { VerifyPage } from "@/features/admin/verify/VerifyPage";

export const metadata = { title: "Xác thực pháp lý" };

export default function Page({ params }: { params: { case_code: string } }) {
  return <VerifyPage caseCode={decodeURIComponent(params.case_code)} />;
}
