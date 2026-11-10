import { createContext, useContext, useState, type ReactNode } from 'react';
import lightTheme from './themes/light';
import darkTheme from './themes/dark';
import CssBaseline from '@mui/material/CssBaseline';
import { ThemeProvider as MuiThemeProvider } from '@mui/material/styles';

const themes = {
  light: lightTheme,
  dark: darkTheme,
};

type ThemeName = keyof typeof themes;

const defaultThemeName: ThemeName = 'light';

const localStorageThemeNameKey = 'app-theme';

const ThemeContext = createContext<{
  themeName: ThemeName;
  setThemeName: (name: ThemeName) => void;
} | null>(null);

export function ThemeProvider({ children }: { children?: ReactNode }) {
  const [themeName, setThemeNameState] = useState<ThemeName>(() => {
    const stored = localStorage.getItem(localStorageThemeNameKey);

    if (!stored) {
      return defaultThemeName;
    }

    if (!(stored in themes)) {
      console.warn(`Unknown theme name in localStorage: ${stored}`);
      return defaultThemeName;
    }

    return stored as ThemeName;
  });

  const setThemeName = (name: ThemeName) => {
    setThemeNameState(name);
    localStorage.setItem(localStorageThemeNameKey, name);
  };

  return (
    <ThemeContext.Provider value={{ themeName, setThemeName }}>
      <MuiThemeProvider theme={themes[themeName]}>
        <CssBaseline />
        {children}
      </MuiThemeProvider>
    </ThemeContext.Provider>
  );
}

export function useTheme() {
  const context = useContext(ThemeContext);
  if (!context) {
    throw new Error('useTheme must be used within ThemeProvider');
  }
  return context;
}
