import type { KnowledgeDoc, KnowledgeDocInfo, KnowledgeDocWritable } from '../types';
import {
  makeCreateHook,
  makeReadHook,
  makeUpdateHook,
  makeDeleteHook,
  makeInfiniteListingHook,
} from '@/lib/crudl-hooks';
import { queryKeys } from './query-keys';

const apiPaths = {
  knowledgeDocs: '/knowledge-docs',
  knowledgeDoc: (id: string) => `/knowledge-docs/${id}`,
};

export const useCreateKnowledgeDoc = makeCreateHook<KnowledgeDocWritable>({
  path: apiPaths.knowledgeDocs,
  queryKey: queryKeys.knowledgeDocs,
});

export const useKnowledgeDoc = makeReadHook<KnowledgeDoc>({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useUpdateKnowledgeDoc = makeUpdateHook<
  Partial<KnowledgeDocWritable>
>({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useDeleteKnowledgeDoc = makeDeleteHook({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useKnowledgeDocs = makeInfiniteListingHook<KnowledgeDocInfo>({
  path: apiPaths.knowledgeDocs,
  queryKey: queryKeys.knowledgeDocs,
});
