import { createContext, useContext } from 'react';
import type { Session } from '../auth-api';

type SessionContextValue = {
  session: Session | null;
  setSession: (session: Session) => void;
  signOut: () => void;
};

export const SessionContext = createContext<SessionContextValue | null>(null);

export function useSession() {
  const context = useContext(SessionContext);
  if (!context) {
    throw new Error('useSession must be used within SessionProvider');
  }

  return context;
}
