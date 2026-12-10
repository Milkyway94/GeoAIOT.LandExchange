import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { PlannedScreen } from "@/components/PlannedScreen";
import { CITIZEN_PUBLIC_SCREENS, type ScreenInfo } from "@/layout/routes";

interface Props {
  params: { slug: string[] };
}

/** Route công khai chưa dựng (còn C-21 tra cứu mã xác minh). */
function resolve(slug: readonly string[]): ScreenInfo | undefined {
  return CITIZEN_PUBLIC_SCREENS[slug.join("/")];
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
