import type { Principal } from '@/types/principal';

export type TicketStatus = 'New' | 'InProgress' | 'Resolved' | 'Closed';
export type TicketPriority = 'Low' | 'Normal' | 'High' | 'Critical';
export type TicketAction = 'take' | 'resolve' | 'reopen' | 'close';

export type Ticket = {
  id: string;
  title: string;
  description: string;
  priority: TicketPriority;
  status: TicketStatus;
  authorId: string;
  authorName: string | null;
  assigneeId: string | null;
  assigneeName: string | null;
  createdAt: string;
  updatedAt: string;
  dueAt: string;
  resolvedAt: string | null;
  isOverdue: boolean;
};

export type TicketWritable = Pick<Ticket, 'title' | 'description' | 'priority'>;

export type TicketHistoryEntry = {
  id: number;
  action: 'Create' | 'Take' | 'Assign' | 'Resolve' | 'Reopen' | 'Close' | 'Deadline';
  actorId: string;
  actorName: string | null;
  fromStatus: TicketStatus | null;
  toStatus: TicketStatus;
  assigneeName: string | null;
  note: string | null;
  createdAt: string;
};

export type TicketComment = {
  id: string;
  ticketId: string;
  authorId: string;
  authorName: string;
  authorRole: 'Employee' | 'Operator';
  body: string;
  createdAt: string;
};

export type OperatorAccount = {
  id: string;
  username: string;
  role: 'Operator';
};

export type Message = {
  id: string;
  author: Principal;
  content: string;
  createdAt: string;
};

export type MessageWritable = Pick<Message, 'content'>;
