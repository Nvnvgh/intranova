import { apiClient } from '@/lib/api-client';
import type {
  OperatorAccount,
  Ticket,
  TicketComment,
  TicketHistoryEntry,
  TicketPriority,
  TicketWritable,
} from './types';

export type TicketContext = {
  ticketId: string;
};

export const apiPaths = {
  tickets: '/tickets',
  ticket: (ticketId: string) => `/tickets/${ticketId}`,
  ticketMessages: ({ ticketId }: TicketContext) =>
    `/tickets/${ticketId}/messages`,
  ticketMessage: (messageId: string, { ticketId }: TicketContext) =>
    `/tickets/${ticketId}/messages/${messageId}`,
};

export const queryKeys = {
  tickets: ['tickets'],
  ticketMessages: ({ ticketId }: TicketContext) =>
    [...queryKeys.tickets, ticketId, 'messages'] as const,
} as const;

function authenticated(
  accessToken: string,
  signal?: AbortSignal,
  headers: Record<string, string> = {},
) {
  return { headers: { Authorization: `Bearer ${accessToken}`, ...headers }, signal };
}

export const ticketApi = {
  list: (accessToken: string, signal: AbortSignal) =>
    apiClient.read<Ticket[]>(
      apiPaths.tickets,
      undefined,
      authenticated(accessToken, signal),
    ),
  /** The idempotency key makes a retried submission return the same ticket. */
  create: (
    accessToken: string,
    values: TicketWritable,
    idempotencyKey: string,
    signal: AbortSignal,
  ) =>
    apiClient.create<Ticket>(
      apiPaths.tickets,
      values,
      authenticated(accessToken, signal, { 'Idempotency-Key': idempotencyKey }),
    ),
  take: (accessToken: string, id: string, signal: AbortSignal) =>
    apiClient.create<Ticket>(
      `${apiPaths.ticket(id)}/take`,
      undefined,
      authenticated(accessToken, signal),
    ),
  assign: (accessToken: string, id: string, assigneeId: string, signal: AbortSignal) =>
    apiClient.create<Ticket>(
      `${apiPaths.ticket(id)}/assign`,
      { assigneeId },
      authenticated(accessToken, signal),
    ),
  resolve: (accessToken: string, id: string, signal: AbortSignal) =>
    setStatus(accessToken, id, 'Resolved', signal),
  reopen: (accessToken: string, id: string, signal: AbortSignal) =>
    setStatus(accessToken, id, 'InProgress', signal),
  close: (accessToken: string, id: string, signal: AbortSignal) =>
    setStatus(accessToken, id, 'Closed', signal),
  changeDeadline: (
    accessToken: string,
    id: string,
    priority: TicketPriority,
    signal: AbortSignal,
  ) =>
    apiClient.update<Ticket>(
      `${apiPaths.ticket(id)}/deadline`,
      { priority },
      authenticated(accessToken, signal),
    ),
  history: (accessToken: string, id: string, signal: AbortSignal) =>
    apiClient.read<TicketHistoryEntry[]>(
      `${apiPaths.ticket(id)}/history`,
      undefined,
      authenticated(accessToken, signal),
    ),
  comments: (accessToken: string, id: string, signal: AbortSignal) =>
    apiClient.read<TicketComment[]>(
      `${apiPaths.ticket(id)}/comments`,
      undefined,
      authenticated(accessToken, signal),
    ),
  addComment: (accessToken: string, id: string, body: string, signal?: AbortSignal) =>
    apiClient.create<TicketComment>(
      `${apiPaths.ticket(id)}/comments`,
      { body },
      authenticated(accessToken, signal),
    ),
  operators: (accessToken: string, signal: AbortSignal) =>
    apiClient.read<OperatorAccount[]>(
      '/users',
      { role: 'Operator' },
      authenticated(accessToken, signal),
    ),
} as const;

function setStatus(accessToken: string, id: string, status: string, signal: AbortSignal) {
  return apiClient.update<Ticket>(
    `${apiPaths.ticket(id)}/status`,
    { status },
    authenticated(accessToken, signal),
  );
}
