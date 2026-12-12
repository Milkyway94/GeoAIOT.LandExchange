import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";

export const metadata = { title: "Chi tiết hồ sơ" };

export default function Page({ params }: { params: { case_code: string } }) {
  return <CaseDetailPage caseCode={decodeURIComponent(params.case_code)} />;
}
