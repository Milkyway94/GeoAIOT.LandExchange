import type { UseQueryResult } from "@tanstack/react-query";
import type { ReactNode } from "react";
import { ActivityIndicator, StyleSheet, View } from "react-native";
import { ApiError, errorMessage } from "@/api/errors";
import { useTheme } from "../theme";
import { RADIUS, SPACE } from "../tokens";
import { Button } from "./Button";
import { Txt } from "./Txt";

export function LoadingState({ label }: { label: string }) {
  const { c } = useTheme();
  return (
    <View style={[styles.box, { borderColor: c.bd2 }]} accessibilityRole="progressbar" accessibilityLabel={label} testID="state-loading">
      <ActivityIndicator color={c.pri} />
      <Txt v="cap">{label}…</Txt>
    </View>
  );
}

export function EmptyState({ title, reason, action }: { title: string; reason: string; action?: ReactNode }) {
  const { c } = useTheme();
  return (
    <View style={[styles.box, styles.left, { borderColor: c.bd2, backgroundColor: c.sf }]} testID="state-empty">
      <Txt v="field">{title}</Txt>
      <Txt v="body">{reason}</Txt>
      {action}
    </View>
  );
}

export function ErrorState({ blockName, message, onRetry }: { blockName: string; message: string; onRetry: () => void }) {
  const { c } = useTheme();
  return (
    <View style={[styles.box, styles.left, { borderColor: c.err, backgroundColor: c.errl }]} accessibilityRole="alert" testID="state-error">
      <Txt v="field" c="err">
        Chưa tải được {blockName.toLowerCase()}
      </Txt>
      <Txt v="body" c="tx">
        {message}
      </Txt>
      <Button label="Thử lại" variant="secondary" compact onPress={onRetry} />
    </View>
  );
}

export function ForbiddenState({ what }: { what: string }) {
  const { c } = useTheme();
  return (
    <View style={[styles.box, styles.left, { borderColor: c.bd, backgroundColor: c.sf }]} testID="state-forbidden">
      <Txt v="field">Bạn không có quyền {what}</Txt>
      <Txt v="body">Nếu cho rằng đây là nhầm lẫn, hãy liên hệ tổng đài hỗ trợ của Sở.</Txt>
    </View>
  );
}

interface QueryBlockProps<T> {
  query: UseQueryResult<T>;
  blockName: string;
  isEmpty?: (data: T) => boolean;
  empty?: { title: string; reason: string; action?: ReactNode };
  forbiddenWhat?: string;
  children: (data: T) => ReactNode;
}

/** Một trong năm trạng thái của một khối: đang tải, lỗi, không có quyền, rỗng, bình thường (8.5 Bảng). */
export function QueryBlock<T>({ query, blockName, isEmpty, empty, forbiddenWhat, children }: QueryBlockProps<T>) {
  if (query.isPending) return <LoadingState label={`Đang tải ${blockName.toLowerCase()}`} />;
  if (query.isError) {
    const err = query.error;
    if (err instanceof ApiError && err.kind === "forbidden") return <ForbiddenState what={forbiddenWhat ?? `xem “${blockName}”`} />;
    return <ErrorState blockName={blockName} message={errorMessage(err)} onRetry={() => void query.refetch()} />;
  }
  if (isEmpty && empty && isEmpty(query.data)) return <EmptyState {...empty} />;
  return <>{children(query.data)}</>;
}

const styles = StyleSheet.create({
  box: {
    borderWidth: 1,
    borderRadius: RADIUS.card,
    padding: SPACE.s16,
    gap: SPACE.s8,
    alignItems: "center",
    flexDirection: "column",
  },
  left: { alignItems: "stretch" },
});
