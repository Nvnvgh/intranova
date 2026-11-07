import {
  makeCreateListableHook,
  makeDeleteListableHook,
  makePaginationHook,
  makeReadListableHook,
  makeUpdateListableHook,
} from '@/lib/hook/listable';
import type {
  KnowledgeDoc,
  KnowledgeDocInfo,
  KnowledgeDocWritable,
} from '../types';
import { apiPaths, queryKeys } from '../api';

export const useCreateKnowledgeDoc =
  makeCreateListableHook<KnowledgeDocWritable>({
    path: apiPaths.knowledgeDocs,
    queryKey: queryKeys.knowledgeDocs,
  });

export const useKnowledgeDoc = makeReadListableHook<KnowledgeDoc>({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useUpdateKnowledgeDoc = makeUpdateListableHook<
  Partial<KnowledgeDocWritable>
>({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useDeleteKnowledgeDoc = makeDeleteListableHook({
  path: apiPaths.knowledgeDoc,
  queryKey: queryKeys.knowledgeDocs,
});

export const useKnowledgeDocs = makePaginationHook<KnowledgeDocInfo>({
  path: apiPaths.knowledgeDocs,
  queryKey: queryKeys.knowledgeDocs,
});
