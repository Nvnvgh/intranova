export type Chat = {
  id: string;
  title: string;
};

export type ChatWritable = Pick<Chat, 'title'>;

export type Message = {
  id: string;
  authorId: string;
  content: string;
  createdAt: string;
};

export type MessageWritable = Pick<Message, 'content'>;
