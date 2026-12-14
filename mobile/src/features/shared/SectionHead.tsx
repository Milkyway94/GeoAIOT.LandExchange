import { Row } from "@/design/components/Surface";
import { TextLink } from "@/design/components/Button";
import { Txt } from "@/design/components/Txt";
import { MockNote } from "@/design/components/MockNote";

/** Tiêu đề mục kèm liên kết bên phải (tuỳ chọn) và nhãn dữ liệu giả lập khi chạy giả lập. */
export function SectionHead({ title, link, mock }: { title: string; link?: { label: string; onPress: () => void }; mock?: boolean }) {
  return (
    <Row style={{ justifyContent: "space-between", flexWrap: "wrap" }}>
      <Row gap={8} style={{ flexShrink: 1 }}>
        <Txt v="sec" accessibilityRole="header">
          {title}
        </Txt>
        {mock ? <MockNote /> : null}
      </Row>
      {link ? <TextLink label={link.label} onPress={link.onPress} /> : null}
    </Row>
  );
}
