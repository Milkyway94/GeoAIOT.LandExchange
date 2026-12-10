import { ListingDetailPage } from "@/features/public/listing/ListingDetailPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT.tin?.title };

interface Props {
  params: { id: string };
}

// CẦN CHỐT: docs/07 ghi /tin/:listing_code nhưng hợp đồng GET /listings/{id} nhận uuid và không có listing_code.
export default function Page({ params }: Props) {
  return <ListingDetailPage id={params.id} />;
}
