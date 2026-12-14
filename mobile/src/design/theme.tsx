// Chế độ màu: sáng mặc định, tối khi người dùng chọn (docs/08 mục 8.2). Chỉ giữ trong bộ nhớ.
import { createContext, useContext, useMemo, useState, type ReactNode } from "react";
import { DARK, LIGHT, type Palette } from "./tokens";

export type ThemeMode = "light" | "dark";

interface ThemeValue {
  mode: ThemeMode;
  c: Palette;
  toggle: () => void;
}

const ThemeContext = createContext<ThemeValue>({ mode: "light", c: LIGHT, toggle: () => undefined });

export function ThemeProvider({ children, initial = "light" }: { children: ReactNode; initial?: ThemeMode }) {
  const [mode, setMode] = useState<ThemeMode>(initial);
  const value = useMemo<ThemeValue>(
    () => ({ mode, c: mode === "dark" ? DARK : LIGHT, toggle: () => setMode((m) => (m === "dark" ? "light" : "dark")) }),
    [mode],
  );
  return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>;
}

export function useTheme(): ThemeValue {
  return useContext(ThemeContext);
}
