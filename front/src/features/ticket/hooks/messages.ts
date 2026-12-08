import {
  makeCreateListableHook,
  makeDeleteListableHook,
  makePaginationHook,
  makeReadListableHook,
  makeUpdateListableHook,
} from '@/lib/hook/listable';
import type { Message, MessageWritable } from '../types';
import { apiPaths, queryKeys, type TicketContext } from '../api';

export const useCreateMessage = makeCreateListableHook<
  MessageWritable,
  TicketContext
>({
  path: apiPaths.ticketMessages,
  queryKey: queryKeys.ticketMessages,
});

export const useMessage = makeReadListableHook<Message, TicketContext>({
  path: apiPaths.ticketMessage,
  queryKey: queryKeys.ticketMessages,
});

export const useUpdateMessage = makeUpdateListableHook<
  Partial<MessageWritable>,
  TicketContext
>({
  path: apiPaths.ticketMessage,
  queryKey: queryKeys.ticketMessages,
});

export const useDeleteMessage = makeDeleteListableHook<TicketContext>({
  path: apiPaths.ticketMessage,
  queryKey: queryKeys.ticketMessages,
});

export const useMessages = makePaginationHook<Message, TicketContext>({
  path: apiPaths.ticketMessages,
  queryKey: queryKeys.ticketMessages,
});
