import { Linking } from "react-native";
import { TextLink } from "@/design/components/Button";
import { Txt } from "@/design/components/Txt";
import { LOCALITY, telHref } from "@/lib/locality";

/** Tổng đài của bản triển khai (EXPO_PUBLIC_SUPPORT_HOTLINE); chưa đặt thì báo trung tính, không có nút gọi. */
export function HotlineLink() {
  const hotline = LOCALITY.supportHotline;
  const href = telHref(hotline);
  if (!hotline) return <Txt v="cap">Tổng đài hỗ trợ: chưa công bố</Txt>;
  if (!href) return <Txt v="cap">Tổng đài {hotline}</Txt>;
  return <TextLink label={`Tổng đài ${hotline}`} onPress={() => void Linking.openURL(href)} />;
}
