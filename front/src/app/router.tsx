import { createBrowserRouter } from 'react-router-dom';
// import { HomePage } from './routes/home';
import { LoginPage } from './routes/login';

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

export const router = createBrowserRouter([
  // {
  //   path: paths.home,
  //   element: <HomePage />,
  // },
  {
    path: paths.auth.login,
    element: <LoginPage />,
  },
  // {
  //   path: paths.me.settings,
  //   element: <></>,
  // },
  // {
  //   path: paths.users.list,
  //   element: <></>,
  // },
  // {
  //   path: paths.users.profile.pattern,
  //   element: <></>,
  // },
  // {
  //   path: paths.chats.list,
  //   element: <></>,
  // },
  // {
  //   path: paths.chats.chat.pattern,
  //   element: <></>,
  // },
  // {
  //   path: paths.tickets.list,
  //   element: <></>,
  // },
  // {
  //   path: paths.tickets.ticket.pattern,
  //   element: <></>,
  // },
  // {
  //   path: paths.knowledge.docs,
  //   element: <></>,
  // },
  // {
  //   path: paths.knowledge.doc.pattern,
  //   element: <></>,
  // },
  {
    path: '*',
    element: <>404 Not found</>,
  },
]);
