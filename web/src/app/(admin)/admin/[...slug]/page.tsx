import { notFound } from "next/navigation";
import { PlannedScreen } from "@/components/PlannedScreen";
import { findAdminScreen } from "@/layout/routes";

interface Props {
  params: { slug: string[] };
}

/** Màn quản trị chưa dựng trong khung (A-02..A-21). Đường dẫn lạ thì 404. */
export default function Page({ params }: Props) {
  const path = `/admin/${params.slug.join("/")}`;
  const screen = findAdminScreen(path);
  if (!screen || screen.href !== path) notFound();
  return <PlannedScreen screen={screen} variant="admin" />;
}
