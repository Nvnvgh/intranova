import { createBrowserRouter, Navigate } from 'react-router-dom';

export function makePath<const P extends string[]>(
  fn: (params: { [K in P[number]]: string }) => string,
  params: P,
) {
  const patternParams = Object.fromEntries(params.map((p) => [p, `:${p}`])) as {
    [K in P[number]]: string;
  };

  return {
    pattern: fn(patternParams),
    build: fn,
  };
}

export const paths = {
  home: '/',

  auth: {
    signup: 'signup',
    login: 'login',
  },

  me: {
    settings: 'settings',
  },

  users: {
    list: 'users',
    profile: makePath(({ userId }) => `users/${userId}`, ['userId']),
  },

  chats: {
    list: 'chats',
    chat: makePath(({ chatId }) => `chats/${chatId}`, ['chatId']),
  },

  tickets: {
    list: 'tickets',
    ticket: makePath(({ ticketId }) => `tickets/${ticketId}`, ['ticketId']),
  },

  knowledge: {
    docs: 'knowledge-base/docs',
    doc: makePath(({ docId }) => `knowledge-base/docs/${docId}`, ['docId']),
  },
};

const pending = <p role="status" style={{ textAlign: 'center' }}>Загрузка IntraNova…</p>;

export const router = createBrowserRouter([
  { path: paths.home, element: <Navigate to="/tickets" replace /> },
  {
    path: paths.auth.login,
    hydrateFallbackElement: pending,
    lazy: async () => {
      const { LoginRoute } = await import('./routes/login');
      return { Component: LoginRoute };
    },
  },
  {
    path: paths.tickets.list,
    hydrateFallbackElement: pending,
    lazy: async () => {
      const { TicketsRoute } = await import('./routes/tickets');
      return { Component: TicketsRoute };
    },
  },
  {
    path: '*',
    element: <Navigate to="/" replace />,
  },
]);
