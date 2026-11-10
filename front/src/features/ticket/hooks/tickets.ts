import {
  makeCreateListableHook,
  makeDeleteListableHook,
  makePaginationHook,
  makeReadListableHook,
  makeUpdateListableHook,
} from '@/lib/hook/listable';
import type { Ticket, TicketWritable } from '../types';
import { apiPaths, queryKeys } from '../api';

export const useCreateTicket = makeCreateListableHook<TicketWritable>({
  path: apiPaths.tickets,
  queryKey: queryKeys.tickets,
});

export const useTicket = makeReadListableHook<Ticket>({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useUpdateTicket = makeUpdateListableHook<Partial<TicketWritable>>({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useDeleteTicket = makeDeleteListableHook({
  path: apiPaths.ticket,
  queryKey: queryKeys.tickets,
});

export const useTickets = makePaginationHook<Ticket>({
  path: apiPaths.tickets,
  queryKey: queryKeys.tickets,
});
