import { useState } from 'react';
import type { FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import ToggleButton from '@mui/material/ToggleButton';
import ToggleButtonGroup from '@mui/material/ToggleButtonGroup';
import Typography from '@mui/material/Typography';
import { Navigate } from 'react-router-dom';
import { login, registerEmployee } from '@/features/auth/auth-api';
import { useSession } from '@/features/auth/session';
import { getApiError, isApiStatus } from '@/lib/api-client';

type AuthMode = 'login' | 'register';

export function LoginRoute() {
  const { session } = useSession();
  return session ? <Navigate to="/tickets" replace /> : <LoginPage />;
}

function LoginPage() {
  const { setSession } = useSession();
  const [mode, setMode] = useState<AuthMode>('login');
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isRegistering = mode === 'register';
  const heading = isRegistering ? 'Создать учётную запись' : 'Войти в IntraNova';
  const submitLabel = isRegistering ? 'Зарегистрироваться' : 'Войти';
  const pendingLabel = isRegistering ? 'Создаём учётную запись…' : 'Входим…';

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;

    setError(null);
    const cleanUsername = username.trim();
    if (!/^[a-zA-Z0-9._-]{3,50}$/.test(cleanUsername)) {
      setError(
        isRegistering
          ? 'Укажите имя из 3–50 латинских букв, цифр, точек, дефисов или знаков подчёркивания.'
          : 'Проверьте имя пользователя и пароль.',
      );
      return;
    }
    if (
      isRegistering &&
      (password.length < 12 || password.length > 128 || !password.trim())
    ) {
      setError('Введите от 12 до 128 символов. Одних пробелов недостаточно.');
      return;
    }

    const credentials = { username: cleanUsername, password };
    let accountCreated = false;
    setPending(true);
    try {
      if (isRegistering) {
        await registerEmployee(credentials);
        accountCreated = true;
      }

      setSession(await login(credentials));
      setPassword('');
    } catch (requestError) {
      if (accountCreated) {
        setMode('login');
        setPassword('');
        setError(
          'Учётная запись создана, но автоматический вход не удался. Войдите с новым паролем.',
        );
      } else if (isRegistering && isApiStatus(requestError, 409)) {
        setError('Это имя пользователя уже занято.');
      } else if (!isRegistering && isApiStatus(requestError, 401)) {
        setError('Неверное имя пользователя или пароль.');
      } else {
        setError(
          getApiError(
            requestError,
            isRegistering
              ? 'Не удалось создать учётную запись. Попробуйте ещё раз.'
              : 'Не удалось войти. Попробуйте ещё раз.',
          ),
        );
      }
    } finally {
      setPending(false);
    }
  }

  return (
    <Stack
      component="main"
      sx={{
        minHeight: '100dvh',
        justifyContent: 'center',
        alignItems: 'center',
        px: { xs: 2, sm: 3 },
        py: { xs: 3, sm: 6 },
        bgcolor: 'background.default',
      }}
    >
      <Stack spacing={2.5} sx={{ width: '100%', maxWidth: 440 }}>
        <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
          <Box
            aria-hidden="true"
            sx={{
              display: 'grid',
              placeItems: 'center',
              width: 44,
              height: 44,
              borderRadius: '10px',
              bgcolor: '#13263c',
              color: '#f5f8fc',
              fontSize: 16,
              fontWeight: 700,
            }}
          >
            IN
          </Box>
          <Box>
            <Typography
              variant="h6"
              component="div"
              sx={{ fontWeight: 750, lineHeight: 1.2 }}
            >
              IntraNova
            </Typography>
            <Typography variant="body2" color="text.secondary">
              Корпоративная поддержка
            </Typography>
          </Box>
        </Stack>

        <Paper
          component="section"
          aria-labelledby="auth-heading"
          variant="outlined"
          sx={{ p: { xs: 2.5, sm: 4 }, bgcolor: 'background.paper' }}
        >
          <Stack spacing={2.5}>
            <ToggleButtonGroup
              aria-label="Действие с учётной записью"
              exclusive
              fullWidth
              size="small"
              color="primary"
              value={mode}
              disabled={pending}
              onChange={(_, newMode: AuthMode | null) => {
                if (newMode && newMode !== mode) {
                  setMode(newMode);
                  setError(null);
                  setPassword('');
                }
              }}
              sx={{ '& .MuiToggleButton-root': { textTransform: 'none' } }}
            >
              <ToggleButton value="login">Вход</ToggleButton>
              <ToggleButton value="register">Регистрация</ToggleButton>
            </ToggleButtonGroup>

            <Box>
              <Typography
                id="auth-heading"
                component="h1"
                variant="h5"
                sx={{ fontWeight: 700, mb: 0.5 }}
              >
                {heading}
              </Typography>
              <Typography variant="body2" color="text.secondary">
                {isRegistering
                  ? 'Регистрация создаёт учётную запись сотрудника.'
                  : 'Введите данные своей учётной записи.'}
              </Typography>
            </Box>

            <Stack
              component="form"
              spacing={2}
              onSubmit={handleSubmit}
              aria-busy={pending}
            >
              {error && <Alert severity="error">{error}</Alert>}
              <TextField
                id="auth-username"
                label="Имя пользователя"
                name="username"
                autoComplete="username"
                required
                fullWidth
                disabled={pending}
                value={username}
                onChange={(event) => setUsername(event.target.value)}
                slotProps={{
                  htmlInput: { maxLength: 50, autoCapitalize: 'none' },
                }}
              />
              <TextField
                id="auth-password"
                label="Пароль"
                name="password"
                type="password"
                autoComplete={isRegistering ? 'new-password' : 'current-password'}
                required
                fullWidth
                disabled={pending}
                value={password}
                onChange={(event) => setPassword(event.target.value)}
                helperText={isRegistering ? 'От 12 до 128 символов.' : undefined}
                slotProps={{ htmlInput: { maxLength: 128 } }}
              />
              <Button
                type="submit"
                variant="contained"
                size="large"
                disabled={pending}
                disableElevation
              >
                {pending ? pendingLabel : submitLabel}
              </Button>
            </Stack>
          </Stack>
        </Paper>
      </Stack>
    </Stack>
  );
}
