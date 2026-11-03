import type { Message, MessageWritable } from '../types';
import {
  makeCreateHook,
  makeReadHook,
  makeUpdateHook,
  makeDeleteHook,
  makeInfiniteListingHook,
} from '@/lib/crudl-hooks';
import { queryKeys } from './query-keys';

const apiPaths = {
  messages: (ticketId: string) => `/tickets/${ticketId}/messages`,
  message: (ticketId: string, messageId: string) =>
    `/tickets/${ticketId}/messages/${messageId}`,
};

export type TicketContext = {
  ticketId: string;
};

function getMessagesPath({ ticketId }: TicketContext) {
  return apiPaths.messages(ticketId);
}

function getMessagePath(messageId: string, { ticketId }: TicketContext) {
  return apiPaths.message(ticketId, messageId);
}

function getQueryKey({ ticketId }: TicketContext) {
  return queryKeys.ticketMessages(ticketId);
}

export const useCreateMessage = makeCreateHook<MessageWritable, TicketContext>({
  path: getMessagesPath,
  queryKey: getQueryKey,
});

export const useMessage = makeReadHook<Message, TicketContext>({
  path: getMessagePath,
  queryKey: getQueryKey,
});

export const useUpdateMessage = makeUpdateHook<
  Partial<MessageWritable>,
  TicketContext
>({
  path: getMessagePath,
  queryKey: getQueryKey,
});

export const useDeleteMessage = makeDeleteHook<TicketContext>({
  path: getMessagePath,
  queryKey: getQueryKey,
});

export const useMessages = makeInfiniteListingHook<Message, TicketContext>({
  path: getMessagesPath,
  queryKey: getQueryKey,
});
