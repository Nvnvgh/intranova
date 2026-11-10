import type { Principal } from '@/types/principal';

export type TicketStatus = 'New' | 'InProgress' | 'Resolved';
export type TicketAction = 'take' | 'resolve';

export type Ticket = {
  id: string;
  title: string;
  description: string;
  authorId: string;
  assigneeId: string | null;
  status: TicketStatus;
  createdAt: string;
  updatedAt: string;
};

export type TicketWritable = Pick<Ticket, 'title' | 'description'>;

export type Message = {
  id: string;
  author: Principal;
  content: string;
  createdAt: string;
};

export type MessageWritable = Pick<Message, 'content'>;
