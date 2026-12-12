import { MapPage } from "@/features/public/map/MapPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["ban-do"]?.title };

export default function Page() {
  return <MapPage />;
}
