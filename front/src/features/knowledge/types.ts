import type { Principal } from '@/types/principal';

export type KnowledgeDocInfo = {
  id: string;
  title: string;
  author: Principal;
  tags: string[];
  createdAt: string;
  updatedAt: string;
};

export type KnowledgeDoc = KnowledgeDocInfo & {
  content: string;
};

export type KnowledgeDocWritable = Pick<
  KnowledgeDoc,
  'title' | 'author' | 'tags' | 'content'
>;
