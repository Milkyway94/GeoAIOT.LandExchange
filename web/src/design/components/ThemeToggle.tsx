"use client";

import { Moon, Sun } from "lucide-react";
import { useEffect, useState } from "react";

type Theme = "light" | "dark";
const STORAGE_KEY = "san-theme";

function applyTheme(theme: Theme): void {
  document.documentElement.setAttribute("data-theme", theme);
  document.body.setAttribute("data-theme", theme);
}

interface ThemeToggleProps {
  small?: boolean;
}

/** Nút chuyển chế độ (8.2): đặt data-theme trên cả html và body. Mặc định là sáng. */
export function ThemeToggle({ small }: ThemeToggleProps) {
  const [theme, setTheme] = useState<Theme>("light");

  useEffect(() => {
    const saved = window.localStorage.getItem(STORAGE_KEY);
    if (saved === "dark") {
      setTheme("dark");
      applyTheme("dark");
    }
  }, []);

  function handleClick(): void {
    const next: Theme = theme === "light" ? "dark" : "light";
    setTheme(next);
    applyTheme(next);
    window.localStorage.setItem(STORAGE_KEY, next);
  }

  const label = theme === "light" ? "Chuyển sang chế độ tối" : "Chuyển sang chế độ sáng";
  const size = small ? 14 : 16;
  return (
    <button
      type="button"
      id="thm-toggle"
      className={small ? "tg tg--sm" : "tg"}
      onClick={handleClick}
      aria-label={label}
      title={label}
    >
      {theme === "light" ? <Moon size={size} aria-hidden="true" /> : <Sun size={size} aria-hidden="true" />}
    </button>
  );
}
