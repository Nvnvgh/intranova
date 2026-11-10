import { apiClient } from '@/lib/api-client';
import type { Ticket, TicketWritable } from './types';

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

function authenticated(accessToken: string, signal?: AbortSignal) {
  return { headers: { Authorization: `Bearer ${accessToken}` }, signal };
}

export const ticketApi = {
  list: (accessToken: string, signal: AbortSignal) =>
    apiClient.read<Ticket[]>(
      apiPaths.tickets,
      undefined,
      authenticated(accessToken, signal),
    ),
  create: (accessToken: string, values: TicketWritable, signal: AbortSignal) =>
    apiClient.create<Ticket>(
      apiPaths.tickets,
      values,
      authenticated(accessToken, signal),
    ),
  take: (accessToken: string, id: string, signal: AbortSignal) =>
    apiClient.create<Ticket>(
      `${apiPaths.ticket(id)}/take`,
      undefined,
      authenticated(accessToken, signal),
    ),
  resolve: (accessToken: string, id: string, signal: AbortSignal) =>
    apiClient.update<Ticket>(
      `${apiPaths.ticket(id)}/status`,
      { status: 'Resolved' },
      authenticated(accessToken, signal),
    ),
} as const;
