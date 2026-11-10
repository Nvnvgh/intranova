import { useCallback, useEffect, useRef, useState } from 'react';
import { getApiError, isApiStatus } from '@/lib/api-client';
import { ticketApi } from '../api';
import type { Ticket, TicketAction, TicketWritable } from '../types';

type TicketChange =
  | { type: 'create'; values: TicketWritable }
  | { type: TicketAction; id: string };

export type TicketFeedback = {
  scope: 'form' | 'queue';
  severity: 'error' | 'warning' | 'success';
  message: string;
};

function describeListError(error: unknown) {
  if (isApiStatus(error, 403)) {
    return 'У вашей учётной записи нет доступа к списку заявок.';
  }
  return getApiError(error, 'Не удалось загрузить заявки. Попробуйте ещё раз.');
}

function describeChangeError(error: unknown, change: TicketChange): string {
  if (isApiStatus(error, 400) && change.type === 'create') {
    return 'Проверьте тему и описание заявки, затем попробуйте ещё раз.';
  }
  if (isApiStatus(error, 403)) {
    return 'У вашей учётной записи нет доступа к этому действию.';
  }
  if (isApiStatus(error, 404)) {
    return 'Заявка больше недоступна. Список обновляется.';
  }
  if (isApiStatus(error, 409)) {
    return 'Статус заявки уже изменился. Список обновляется.';
  }
  return getApiError(
    error,
    change.type === 'create'
      ? 'Не удалось создать заявку. Попробуйте ещё раз.'
      : 'Не удалось изменить заявку. Попробуйте ещё раз.',
  );
}

const successMessages = {
  create: 'Заявка создана.',
  take: 'Заявка назначена вам.',
  resolve: 'Заявка отмечена как решённая.',
} as const;

export function useTickets(accessToken: string, onUnauthorized: () => void) {
  const [tickets, setTickets] = useState<Ticket[] | null>(null);
  const [loading, setLoading] = useState(true);
  const [listError, setListError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<TicketFeedback | null>(null);
  const [pendingChange, setPendingChange] = useState<TicketChange | null>(null);
  const listRequest = useRef<AbortController | null>(null);
  const changeRequest = useRef<AbortController | null>(null);

  const fetchTickets = useCallback(() => {
    listRequest.current?.abort();
    const controller = new AbortController();
    listRequest.current = controller;

    return ticketApi.list(accessToken, controller.signal)
      .then((results) => {
        if (!controller.signal.aborted) {
          setTickets(results);
          setListError(null);
        }
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        if (isApiStatus(error, 401)) {
          onUnauthorized();
        } else {
          setListError(describeListError(error));
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
  }, [accessToken, onUnauthorized]);

  const refresh = () => {
    setLoading(true);
    setListError(null);
    return fetchTickets();
  };

  useEffect(() => {
    void fetchTickets();
    return () => {
      listRequest.current?.abort();
      changeRequest.current?.abort();
      changeRequest.current = null;
    };
  }, [fetchTickets]);

  async function save(change: TicketChange) {
    if (changeRequest.current) return false;
    const controller = new AbortController();
    const scope = change.type === 'create' ? 'form' : 'queue';
    changeRequest.current = controller;
    setPendingChange(change);
    setFeedback(null);

    try {
      const ticket =
        change.type === 'create'
          ? await ticketApi.create(accessToken, change.values, controller.signal)
          : await ticketApi[change.type](accessToken, change.id, controller.signal);
      if (controller.signal.aborted) return false;

      setTickets((current) => {
        if (current?.some(({ id }) => id === ticket.id)) {
          return current.map((item) => (item.id === ticket.id ? ticket : item));
        }
        return [ticket, ...(current ?? [])];
      });
      setFeedback({ scope, severity: 'success', message: successMessages[change.type] });
      void refresh();
      return true;
    } catch (error) {
      if (controller.signal.aborted) return false;
      if (isApiStatus(error, 401)) {
        onUnauthorized();
      } else {
        const refreshQueue = isApiStatus(error, 404) || isApiStatus(error, 409);
        setFeedback({
          scope,
          severity: refreshQueue ? 'warning' : 'error',
          message: describeChangeError(error, change),
        });
        if (refreshQueue) void refresh();
      }
      return false;
    } finally {
      if (changeRequest.current === controller) {
        changeRequest.current = null;
        setPendingChange(null);
      }
    }
  }

  return { tickets, loading, listError, refresh, pendingChange, save, feedback };
}
