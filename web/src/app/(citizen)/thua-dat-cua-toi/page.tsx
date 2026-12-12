import { PlannedScreen } from "@/components/PlannedScreen";
import { CITIZEN_PRIVATE_SCREENS } from "@/layout/routes";

const screen = CITIZEN_PRIVATE_SCREENS["thua-dat-cua-toi"]!;

export const metadata = { title: screen.title };

export default function Page() {
  return <PlannedScreen screen={screen} variant="citizen" />;
}
