import type { Principal } from '@/types/principal';

export type Ticket = {
  id: string;
  title: string;
  description: string;
  author: Principal;
  assignee: Principal[];
  status?: string | null;
  priority?: string | null;
  tags: string[];
  createdAt: string;
  updatedAt: string;
};

export type TicketWritable = Pick<
  Ticket,
  | 'title'
  | 'description'
  | 'author'
  | 'assignee'
  | 'status'
  | 'priority'
  | 'tags'
>;

export type Message = {
  id: string;
  author: Principal;
  content: string;
  createdAt: string;
};

export type MessageWritable = Pick<Message, 'content'>;
