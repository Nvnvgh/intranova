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
  chatMessages: (chatId: string) => `/chats/${chatId}/messages`,
  chatMessage: (chatId: string, messageId: string) =>
    `/chats/${chatId}/messages/${messageId}`,
};

export type ChatContext = {
  chatId: string;
};

function getChatMessagesPath({ chatId }: ChatContext) {
  return apiPaths.chatMessages(chatId);
}

function getChatMessagePath(messageId: string, { chatId }: ChatContext) {
  return apiPaths.chatMessage(chatId, messageId);
}

function getChatMessagesQueryKey({ chatId }: ChatContext) {
  return queryKeys.chatMessages(chatId);
}

export const useCreateMessage = makeCreateHook<MessageWritable, ChatContext>({
  path: getChatMessagesPath,
  queryKey: getChatMessagesQueryKey,
});

export const useMessage = makeReadHook<Message, ChatContext>({
  path: getChatMessagePath,
  queryKey: getChatMessagesQueryKey,
});

export const useUpdateMessage = makeUpdateHook<MessageWritable, ChatContext>({
  path: getChatMessagePath,
  queryKey: getChatMessagesQueryKey,
});

export const useDeleteMessage = makeDeleteHook<ChatContext>({
  path: getChatMessagePath,
  queryKey: getChatMessagesQueryKey,
});

export const useMessages = makeInfiniteListingHook<Message, ChatContext>({
  path: getChatMessagesPath,
  queryKey: getChatMessagesQueryKey,
});
