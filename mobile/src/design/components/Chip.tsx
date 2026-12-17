import { useState } from "react";
import { Pressable, StyleSheet } from "react-native";
import { useTheme } from "../theme";
import { RADIUS, SPACE, TOUCH_MIN } from "../tokens";
import { OptionSheet } from "./Field";
import { Txt } from "./Txt";

/** Nút lọc .chip (bo 20px là ngoại lệ có chủ ý của bản điện thoại, 8.4). */
export function Chip({ label, on, onPress, testID }: { label: string; on: boolean; onPress: () => void; testID?: string }) {
  const { c } = useTheme();
  return (
    <Pressable
      testID={testID}
      accessibilityRole="button"
      accessibilityState={{ selected: on }}
      onPress={onPress}
      style={[styles.chip, { borderColor: on ? c.pri : c.bd, backgroundColor: on ? c.pril : c.sf }]}
    >
      <Txt v="body" w={on ? 600 : 500} style={{ color: on ? c.pri : c.tx2 }}>
        {label}
      </Txt>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  chip: {
    minHeight: TOUCH_MIN,
    minWidth: TOUCH_MIN,
    paddingHorizontal: 14,
    borderRadius: RADIUS.chip,
    borderWidth: 1,
    justifyContent: "center",
    // Khoảng cách giữa hai vùng chạm liền nhau tối thiểu 8px (8.8) khi chip xuống dòng.
    marginVertical: SPACE.s4,
    marginRight: SPACE.s8,
  },
});

/** Chip lọc mở danh sách chọn; giá trị rỗng ("") là "tất cả". */
export function FilterChip({
  title,
  value,
  options,
  onChange,
  testID,
}: {
  title: string;
  value: string;
  options: readonly { value: string; label: string }[];
  onChange: (v: string) => void;
  testID?: string;
}) {
  const [open, setOpen] = useState(false);
  const current = options.find((o) => o.value === value);
  return (
    <>
      <Chip label={value && current ? current.label : title} on={Boolean(value)} onPress={() => setOpen(true)} testID={testID} />
      <OptionSheet title={title} open={open} value={value} options={options} onClose={() => setOpen(false)} onChange={onChange} testID={testID} />
    </>
  );
}
