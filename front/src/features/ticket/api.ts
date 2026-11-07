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
