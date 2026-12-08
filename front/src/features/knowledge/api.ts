export const apiPaths = {
  knowledgeDocs: '/knowledge-docs',
  knowledgeDoc: (docId: string) => `/knowledge-docs/${docId}`,
};

export const queryKeys = {
  knowledgeDocs: ['knowledgeDocs'] as const,
} as const;
