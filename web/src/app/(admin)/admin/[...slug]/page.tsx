import { notFound } from "next/navigation";
import { PlannedScreen } from "@/components/PlannedScreen";
import { findAdminScreen } from "@/layout/routes";

interface Props {
  params: { slug: string[] };
}

/** Màn quản trị chưa dựng trong khung (A-02..A-21). Đường dẫn lạ thì 404. */
export default function Page({ params }: Props) {
  const screen = findAdminScreen(`/admin/${params.slug.join("/")}`);
  if (!screen) notFound();
  return <PlannedScreen screen={screen} variant="admin" />;
}
