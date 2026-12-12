import { ListingDetailPage } from "@/features/public/listing/ListingDetailPage";
import { viewSource } from "@/features/public/listing/listingView";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT.tin?.title };

interface Props {
  params: { id: string };
  searchParams: { nguon?: string | string[] };
}

// Route /tin/:id theo listing.id (uuid), docs/07 C-04 và docs/04 QT-L7 (task T1.C6).
// Tham số `nguon` chỉ dùng để ghi nguồn lượt xem (search, map, saved); thiếu thì là direct.
export default function Page({ params, searchParams }: Props) {
  const nguon = Array.isArray(searchParams.nguon) ? searchParams.nguon[0] : searchParams.nguon;
  return <ListingDetailPage id={params.id} source={viewSource(nguon)} />;
}
