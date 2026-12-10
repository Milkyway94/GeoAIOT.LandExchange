import { LandPricePage } from "@/features/public/land-price/LandPricePage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["gia-dat"]?.title };

export default function Page() {
  return <LandPricePage />;
}
