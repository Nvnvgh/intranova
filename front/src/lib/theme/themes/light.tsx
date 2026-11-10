import { createTheme, responsiveFontSizes } from '@mui/material/styles';

let theme = createTheme({
  palette: {
    primary: {
      main: '#00796B',
      light: '#4DB6AC',
      dark: '#004D40',
      contrastText: '#FFFFFF',
    },

    secondary: {
      main: '#607D78',
    },

    background: {
      default: '#F7FAF9',
      paper: '#FFFFFF',
    },

    text: {
      primary: '#16312E',
      secondary: '#526763',
      disabled: '#8A9B97',
    },

    divider: '#DCE7E4',
    success: { main: '#2E7D5B' },
    warning: { main: '#996515' },
    error: { main: '#C13D4B' },
    info: { main: '#2877A8' },
  },

  typography: {
    fontFamily: [
      'Inter',
      'Roboto',
      '"Helvetica Neue"',
      'Arial',
      'sans-serif',
    ].join(','),
  },

  shape: {
    borderRadius: '10px',
  },
});

theme = responsiveFontSizes(theme);
export default theme;
