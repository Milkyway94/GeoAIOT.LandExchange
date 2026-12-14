import { CaseDetailPage } from "@/features/citizen/case/CaseDetailPage";

export const metadata = { title: "Chi tiết hồ sơ" };

export default function Page({ params }: { params: { case_code: string } }) {
  return <CaseDetailPage code={decodeURIComponent(params.case_code)} />;
}
