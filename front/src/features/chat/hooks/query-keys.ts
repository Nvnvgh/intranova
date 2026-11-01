export const queryKeys = {
  chats: ['chats'] as const,
  chatMessages: (chatId: string) =>
    [...queryKeys.chats, chatId, 'messages'] as const,
} as const;
