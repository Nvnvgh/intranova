import type { Ticket, TicketWritable } from '../types';
import {
  makeCreateHook,
  makeReadHook,
  makeUpdateHook,
  makeDeleteHook,
  makeInfiniteListingHook,
} from '@/lib/crudl-hooks';
import { queryKeys } from './query-keys';

const apiPaths = {
  tickets: '/tickets',
  ticket: (id: string) => `/tickets/${id}`,
};

export const useCreateTicket = makeCreateHook<TicketWritable>({
  path: apiPaths.tickets,
  queryKey: queryKeys.tickets,
});

export const useTicket = makeReadHook<Ticket>({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useUpdateTicket = makeUpdateHook<Partial<TicketWritable>>({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useDeleteTicket = makeDeleteHook({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useTickets = makeInfiniteListingHook<Ticket>({
  path: apiPaths.tickets,
  queryKey: queryKeys.tickets,
});
