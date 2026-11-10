import { createTheme, responsiveFontSizes } from '@mui/material/styles';

let theme = createTheme({
  palette: {
    primary: {
      main: '#80CBC4',
      light: '#B2DFDB',
      dark: '#4DB6AC',
      contrastText: '#10201D',
    },

    secondary: {
      main: '#A8BCB6',
    },

    background: {
      default: '#101C1A',
      paper: '#1A2A27',
    },

    text: {
      primary: '#E5F0ED',
      secondary: '#A8BCB6',
      disabled: '#718780',
    },

    divider: '#304440',
    success: { main: '#81C784' },
    warning: { main: '#FFD180' },
    error: { main: '#EF9A9A' },
    info: { main: '#81D4FA' },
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
