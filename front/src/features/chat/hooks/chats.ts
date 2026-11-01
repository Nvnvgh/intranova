import type { Chat, ChatWritable } from '../types';
import {
  makeCreateHook,
  makeReadHook,
  makeUpdateHook,
  makeDeleteHook,
  makeInfiniteListingHook,
} from '@/lib/crudl-hooks';
import { queryKeys } from './query-keys';

const apiPaths = {
  chats: '/chats',
  chat: (id: string) => `/chats/${id}`,
};

export const useCreateChat = makeCreateHook<ChatWritable>({
  path: apiPaths.chats,
  queryKey: queryKeys.chats,
});

export const useChat = makeReadHook<Chat>({
  path: apiPaths.chat,
  queryKey: queryKeys.chats,
});

export const useUpdateChat = makeUpdateHook<ChatWritable>({
  path: apiPaths.chat,
  queryKey: queryKeys.chats,
});

export const useDeleteChat = makeDeleteHook({
  path: apiPaths.chat,
  queryKey: queryKeys.chats,
});

export const useChats = makeInfiniteListingHook<Chat>({
  path: apiPaths.chats,
  queryKey: queryKeys.chats,
});
