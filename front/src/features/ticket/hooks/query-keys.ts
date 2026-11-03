export const queryKeys = {
  tickets: ['tickets'],
  ticketMessages: (ticketId: string) =>
    [...queryKeys.tickets, ticketId, 'messages'] as const,
} as const;
