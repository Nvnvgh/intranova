import { useCallback, useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { isSession } from '../auth-api';
import type { Session } from '../auth-api';
import { SessionContext } from './context';

const storageKey = 'intranova.auth.session.v1';
const maxTimerDelay = 2_147_483_647;

function readSession(): Session | null {
  try {
    const stored = window.sessionStorage.getItem(storageKey);
    const candidate: unknown = stored ? JSON.parse(stored) : null;
    return isSession(candidate) ? candidate : null;
  } catch {
    return null;
  }
}

function saveSession(session: Session | null) {
  try {
    if (session) {
      window.sessionStorage.setItem(storageKey, JSON.stringify(session));
    } else {
      window.sessionStorage.removeItem(storageKey);
    }
  } catch {
    // When browser storage is unavailable, the session lasts until reload.
  }
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [session, setCurrentSession] = useState<Session | null>(readSession);

  const setSession = useCallback((newSession: Session) => {
    if (!isSession(newSession)) {
      throw new Error('Сессия недействительна. Войдите снова.');
    }

    saveSession(newSession);
    setCurrentSession(newSession);
  }, []);

  const signOut = useCallback(() => {
    saveSession(null);
    setCurrentSession(null);
  }, []);

  useEffect(() => {
    if (!session) {
      saveSession(null);
      return;
    }

    const expiresAt = Date.parse(session.expiresAtUtc);
    let timeout: number | undefined;
    function checkExpiry() {
      window.clearTimeout(timeout);
      const remaining = expiresAt - Date.now();
      if (remaining <= 0) {
        signOut();
      } else {
        timeout = window.setTimeout(
          checkExpiry,
          Math.min(remaining, maxTimerDelay),
        );
      }
    }

    checkExpiry();
    document.addEventListener('visibilitychange', checkExpiry);
    return () => {
      window.clearTimeout(timeout);
      document.removeEventListener('visibilitychange', checkExpiry);
    };
  }, [session, signOut]);

  const value = useMemo(
    () => ({ session, setSession, signOut }),
    [session, setSession, signOut],
  );

  return (
    <SessionContext.Provider value={value}>{children}</SessionContext.Provider>
  );
}
