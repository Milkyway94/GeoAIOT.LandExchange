import { PublicLedgerPage } from "@/features/public/ledger/PublicLedgerPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["so-cai"]?.title ?? "Sổ cái minh bạch" };

export default function Page() {
  return <PublicLedgerPage />;
}
