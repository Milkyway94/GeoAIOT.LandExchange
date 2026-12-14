import { PaymentPage } from "@/features/citizen/payment/PaymentPage";

export const metadata = { title: "Nộp nghĩa vụ tài chính" };

/** C-11 (docs/07 mục 2): đường dẫn /ho-so/:case_code/thanh-toan, cần đăng nhập VNeID (tiền tố /ho-so). */
export default function Page({ params }: { params: { case_code: string } }) {
  return <PaymentPage code={decodeURIComponent(params.case_code)} />;
}
