import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import Paper from '@mui/material/Paper';
import TextField from '@mui/material/TextField';
import Button from '@mui/material/Button';

export function LoginPage() {
  return (
    <Stack
      sx={{
        minHeight: '100vh',
        justifyContent: 'center',
        alignItems: 'center',
        bgcolor: (t) => t.palette.background.default,
      }}
    >
      <Typography
        sx={{
          fontSize: 32,
          fontWeight: 'bold',
          color: (t) => t.palette.primary.main,
          mb: 2,
        }}
      >
        IntraNova
      </Typography>
      <Paper
        elevation={1}
        sx={{ px: 5, py: 3, bgcolor: (t) => t.palette.background.paper }}
      >
        <Stack spacing={2} useFlexGap sx={{ alignItems: 'center' }}>
          <Typography
            variant="h4"
            sx={{
              color: (t) => t.palette.secondary.main,
            }}
          >
            Вход
          </Typography>
          <TextField label="Имя пользователя" />
          <TextField label="Пароль" />
          <Button variant="contained" sx={{ mt: 3, mb: 2, px: 4, py: 1 }}>
            Войти
          </Button>
        </Stack>
      </Paper>
    </Stack>
  );
}
