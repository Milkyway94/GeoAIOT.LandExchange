import { Check, ChevronDown } from "lucide-react-native";
import { useState } from "react";
import { Modal, Pressable, ScrollView, StyleSheet, TextInput, View, type KeyboardTypeOptions } from "react-native";
import { useTheme } from "../theme";
import { FONT_FAMILY, FONT_SIZE, RADIUS, SPACE, TOUCH_MIN } from "../tokens";
import { Txt } from "./Txt";

interface TextFieldProps {
  label: string;
  value: string;
  onChangeText: (v: string) => void;
  placeholder?: string;
  hint?: string;
  error?: string | null;
  multiline?: boolean;
  keyboardType?: KeyboardTypeOptions;
  /** Ghi rõ bằng chữ trường bắt buộc (8.8), không chỉ dấu sao. */
  required?: boolean;
  testID?: string;
}

/** Ô nhập có nhãn luôn hiển thị; lỗi đặt ngay dưới trường, không xoá dữ liệu đã nhập (8.8). */
export function TextField({ label, value, onChangeText, placeholder, hint, error, multiline, keyboardType, required, testID }: TextFieldProps) {
  const { c } = useTheme();
  const [focus, setFocus] = useState(false);
  return (
    <View style={{ gap: 6 }}>
      <Txt v="lb" w={600} c="tx2">
        {label}
        {required ? " (bắt buộc)" : ""}
      </Txt>
      <TextInput
        testID={testID}
        accessibilityLabel={label}
        accessibilityHint={error ?? hint}
        value={value}
        onChangeText={onChangeText}
        placeholder={placeholder}
        placeholderTextColor={c.tx3}
        multiline={multiline}
        keyboardType={keyboardType}
        onFocus={() => setFocus(true)}
        onBlur={() => setFocus(false)}
        style={[
          styles.input,
          {
            color: c.tx,
            backgroundColor: c.sf,
            borderColor: error ? c.err : focus ? c.pri : c.bd,
            minHeight: multiline ? 120 : TOUCH_MIN + 6,
            textAlignVertical: multiline ? "top" : "center",
          },
        ]}
      />
      {error ? (
        <Txt v="cap" c="err" accessibilityLiveRegion="polite">
          {error}
        </Txt>
      ) : hint ? (
        <Txt v="cap">{hint}</Txt>
      ) : null}
    </View>
  );
}

export interface SelectOption {
  value: string;
  label: string;
}

interface SelectFieldProps {
  label: string;
  value: string | null;
  options: readonly SelectOption[];
  onChange: (v: string) => void;
  placeholder?: string;
  testID?: string;
}

/** Ô chọn: mở danh sách trong lớp nổi; danh mục lấy từ API, không viết cứng (8.6 F4). */
export function SelectField({ label, value, options, onChange, placeholder = "Chọn", testID }: SelectFieldProps) {
  const { c } = useTheme();
  const [open, setOpen] = useState(false);
  const current = options.find((o) => o.value === value);
  return (
    <View style={{ gap: 6 }}>
      <Txt v="lb" w={600} c="tx2">
        {label}
      </Txt>
      <Pressable
        testID={testID}
        accessibilityRole="button"
        accessibilityLabel={`${label}: ${current?.label ?? placeholder}`}
        onPress={() => setOpen(true)}
        style={[styles.input, styles.select, { borderColor: c.bd, backgroundColor: c.sf }]}
      >
        <Txt v="vl" style={{ flex: 1, color: current ? c.tx : c.tx3 }} numberOfLines={1}>
          {current?.label ?? placeholder}
        </Txt>
        <ChevronDown size={18} color={c.tx3} />
      </Pressable>
      <OptionSheet title={label} open={open} value={value} options={options} onClose={() => setOpen(false)} onChange={onChange} testID={testID} />
    </View>
  );
}

interface OptionSheetProps {
  title: string;
  open: boolean;
  value: string | null;
  options: readonly SelectOption[];
  onClose: () => void;
  onChange: (v: string) => void;
  testID?: string;
}

/** Lớp nổi chọn một giá trị từ danh sách (dùng chung cho ô chọn và chip lọc). */
export function OptionSheet({ title, open, value, options, onClose, onChange, testID }: OptionSheetProps) {
  const { c } = useTheme();
  return (
    <Modal visible={open} transparent animationType="fade" onRequestClose={onClose}>
      <Pressable style={styles.backdrop} onPress={onClose} accessibilityLabel="Đóng danh sách">
        <View style={[styles.sheet, { backgroundColor: c.sf, borderColor: c.bd }]}>
          <Txt v="sec" style={{ padding: SPACE.s16 }}>
            {title}
          </Txt>
          <ScrollView style={{ maxHeight: 420 }}>
            {options.map((o) => (
              <Pressable
                key={o.value}
                testID={testID ? `${testID}-${o.value}` : undefined}
                accessibilityRole="button"
                accessibilityState={{ selected: o.value === value }}
                onPress={() => {
                  onChange(o.value);
                  onClose();
                }}
                style={[styles.option, { borderTopColor: c.bd2, backgroundColor: o.value === value ? c.pril : c.sf }]}
              >
                <Txt v="vl" style={{ flex: 1, color: o.value === value ? c.pri : c.tx }}>
                  {o.label}
                </Txt>
                {o.value === value ? <Check size={18} color={c.pri} /> : null}
              </Pressable>
            ))}
          </ScrollView>
        </View>
      </Pressable>
    </Modal>
  );
}

/** Ô đánh dấu có nhãn (cam đoan, chọn khoản nộp). */
export function CheckBox({ label, checked, onChange, testID }: { label: string; checked: boolean; onChange: (v: boolean) => void; testID?: string }) {
  const { c } = useTheme();
  return (
    <Pressable
      testID={testID}
      accessibilityRole="checkbox"
      accessibilityState={{ checked }}
      accessibilityLabel={label}
      onPress={() => onChange(!checked)}
      style={styles.check}
    >
      <View style={[styles.box, { borderColor: checked ? c.pri : c.bd, backgroundColor: checked ? c.pri : c.sf }]}>
        {checked ? <Check size={14} color={c.onPri} strokeWidth={3} /> : null}
      </View>
      <Txt v="body" c="tx" style={{ flex: 1 }}>
        {label}
      </Txt>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  input: {
    borderWidth: 1,
    borderRadius: RADIUS.card,
    paddingHorizontal: 15,
    paddingVertical: 12,
    fontSize: FONT_SIZE.input,
    fontFamily: FONT_FAMILY[400],
  },
  select: { flexDirection: "row", alignItems: "center", gap: SPACE.s8, minHeight: TOUCH_MIN + 6 },
  backdrop: { flex: 1, backgroundColor: "rgba(15,23,42,.35)", justifyContent: "flex-end" },
  sheet: { borderTopLeftRadius: 12, borderTopRightRadius: 12, borderWidth: 1, paddingBottom: SPACE.s24 },
  option: { flexDirection: "row", alignItems: "center", minHeight: TOUCH_MIN + 4, paddingHorizontal: SPACE.s16, borderTopWidth: 1 },
  check: { flexDirection: "row", alignItems: "flex-start", gap: SPACE.s12, minHeight: TOUCH_MIN, paddingVertical: SPACE.s4 },
  box: { width: 22, height: 22, borderRadius: 5, borderWidth: 1.5, alignItems: "center", justifyContent: "center", marginTop: 1 },
});
