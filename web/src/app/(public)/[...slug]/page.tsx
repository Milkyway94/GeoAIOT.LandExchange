import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { PlannedScreen } from "@/components/PlannedScreen";
import { CITIZEN_PUBLIC_SCREENS, type ScreenInfo } from "@/layout/routes";

interface Props {
  params: { slug: string[] };
}

/** Route công khai chưa dựng trong khung. /tin-tuc/:slug dùng chung màn C-22. */
function resolve(slug: readonly string[]): ScreenInfo | undefined {
  const full = slug.join("/");
  const direct = CITIZEN_PUBLIC_SCREENS[full];
  if (direct) return direct;
  if (slug.length === 2 && slug[0] === "tin-tuc") return CITIZEN_PUBLIC_SCREENS["tin-tuc"];
  return undefined;
}

export function generateMetadata({ params }: Props): Metadata {
  const screen = resolve(params.slug);
  return { title: screen?.title ?? "Không tìm thấy trang" };
}

export default function Page({ params }: Props) {
  const screen = resolve(params.slug);
  if (!screen) notFound();
  return <PlannedScreen screen={screen} variant="citizen" />;
}
