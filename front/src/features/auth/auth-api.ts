import { apiClient } from '@/lib/api-client';

export type Session = {
  accessToken: string;
  expiresAtUtc: string;
  user: {
    id: string;
    username: string;
    role: 'Employee' | 'Operator';
  };
};

type Credentials = { username: string; password: string };

export async function registerEmployee(credentials: Credentials) {
  await apiClient.create<unknown, Credentials>('/auth/register', credentials);
}

export async function login(credentials: Credentials): Promise<Session> {
  const response = await apiClient.create<unknown, Credentials>(
    '/auth/login',
    credentials,
  );

  if (!isSession(response)) {
    throw new Error('Сервер вернул некорректную сессию.');
  }

  return response;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export function isSession(value: unknown): value is Session {
  if (!isRecord(value) || !isRecord(value.user)) {
    return false;
  }

  const { accessToken, expiresAtUtc, user } = value;
  return (
    typeof accessToken === 'string' &&
    /^[\w-]+\.[\w-]+\.[\w-]+$/.test(accessToken) &&
    typeof expiresAtUtc === 'string' &&
    Date.parse(expiresAtUtc) > Date.now() &&
    typeof user.id === 'string' &&
    user.id.trim() !== '' &&
    typeof user.username === 'string' &&
    user.username.trim() !== '' &&
    (user.role === 'Employee' || user.role === 'Operator')
  );
}
