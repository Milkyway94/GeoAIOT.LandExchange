import { NewsDetailPage } from "@/features/public/news/NewsDetailPage";

export const metadata = { title: "Tin tức và thông báo" };

interface Props {
  params: { slug: string };
}

export default function Page({ params }: Props) {
  return <NewsDetailPage slug={decodeURIComponent(params.slug)} />;
}
