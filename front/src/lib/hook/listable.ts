import {
  useInfiniteQuery,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { resolvePath, resolveQueryKey } from './hook.shared';
import type { MakeHookProps, MakeIdentityHookProps } from './hook.types';
import type {
  CreatedResource,
  PaginationParams,
  PaginationResponse,
} from '@/types/api';
import { listingKey } from '@/config/query-keys';
import { apiClient } from '@/lib/api-client';

export type MakeCreateListableHook<TContext> = MakeHookProps<TContext>;

export function makeCreateListableHook<
  TReq,
  TContext = undefined,
  TRes = CreatedResource,
>({ path, queryKey }: MakeCreateListableHook<TContext>) {
  function useCreate(context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.create<TRes>(resolvedUrl, data),
      onSuccess: () =>
        queryClient.invalidateQueries({
          queryKey: [...resolvedQueryKey, listingKey],
        }),
    });
  }

  return useCreate as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useCreate>
    : (context: TContext) => ReturnType<typeof useCreate>;
}

export type MakeReadListableHook<TContext> = MakeIdentityHookProps<TContext>;

export function makeReadListableHook<TRes, TContext = undefined>({
  path,
  queryKey,
}: MakeReadListableHook<TContext>) {
  function useRead(identifier: string, context: TContext) {
    const resolvedUrl = path(identifier, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useQuery({
      queryKey: [...resolvedQueryKey, identifier],
      queryFn: () => apiClient.read<TRes>(resolvedUrl),
    });
  }

  return useRead as undefined extends TContext
    ? (identifier: string, context?: TContext) => ReturnType<typeof useRead>
    : (identifier: string, context: TContext) => ReturnType<typeof useRead>;
}

export type MakeUpdateListableHook<TContext> = MakeIdentityHookProps<TContext>;

export function makeUpdateListableHook<
  TReq,
  TContext = undefined,
  TRes = unknown,
>({ path, queryKey }: MakeUpdateListableHook<TContext>) {
  function useUpdate(identifier: string, context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = path(identifier, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.update<TRes>(resolvedUrl, data),
      onSuccess: () =>
        Promise.all([
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, listingKey],
          }),
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, identifier],
          }),
        ]),
    });
  }

  return useUpdate as undefined extends TContext
    ? (identifier: string, context?: TContext) => ReturnType<typeof useUpdate>
    : (identifier: string, context: TContext) => ReturnType<typeof useUpdate>;
}

export type MakePutListableHook<TContext> = MakeIdentityHookProps<TContext>;

export function makePutListableHook<
  TReq,
  TContext = undefined,
  TRes = unknown,
>({ path, queryKey }: MakePutListableHook<TContext>) {
  function usePut(identifier: string, context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = path(identifier, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.put<TRes>(resolvedUrl, data),
      onSuccess: () =>
        Promise.all([
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, listingKey],
          }),
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, identifier],
          }),
        ]),
    });
  }

  return usePut as undefined extends TContext
    ? (identifier: string, context?: TContext) => ReturnType<typeof usePut>
    : (identifier: string, context: TContext) => ReturnType<typeof usePut>;
}

export type MakeDeleteListableHook<TContext> = MakeIdentityHookProps<TContext>;

export function makeDeleteListableHook<TContext = undefined, TRes = unknown>({
  path,
  queryKey,
}: MakeDeleteListableHook<TContext>) {
  function useDelete(identifier: string, context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = path(identifier, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: () => apiClient.delete<TRes>(resolvedUrl),
      onSuccess: () =>
        Promise.all([
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, listingKey],
          }),
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, identifier],
          }),
        ]),
    });
  }

  return useDelete as undefined extends TContext
    ? (identifier: string, context?: TContext) => ReturnType<typeof useDelete>
    : (identifier: string, context: TContext) => ReturnType<typeof useDelete>;
}

export type MakeListHook<TContext> = MakeHookProps<TContext>;

export function makeListHook<TRes, TContext = undefined>({
  path,
  queryKey,
}: MakeListHook<TContext>) {
  function useList(context: TContext) {
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useQuery({
      queryKey: [...resolvedQueryKey, listingKey],
      queryFn: () => apiClient.read<TRes>(resolvedUrl),
    });
  }

  return useList as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useList>
    : (context: TContext) => ReturnType<typeof useList>;
}

export type MakePaginationHook<TContext> = MakeHookProps<TContext>;

export type PaginationContext<
  TFilters extends Record<string, any>,
  TContext,
> = undefined extends TContext
  ?
      | {
          initialPage?: number;
          params?: PaginationParams<TFilters>;
          context?: TContext;
        }
      | undefined
  : {
      initialPage?: number;
      params?: PaginationParams<TFilters>;
      context: TContext;
    };

export function makePaginationHook<
  TFilters extends Record<string, any> = {},
  TContext = undefined,
>({ path, queryKey }: MakePaginationHook<TContext>) {
  function usePagination(
    paginationContext: PaginationContext<TFilters, TContext>,
  ) {
    const { initialPage = 1, params, context } = paginationContext || {};
    const resolvedPath = resolvePath(path, context as TContext);
    const resolvedQueryKey = resolveQueryKey(queryKey, context as TContext);

    return useInfiniteQuery({
      queryKey: [...resolvedQueryKey, listingKey, params, initialPage],
      queryFn: ({ pageParam }) =>
        apiClient.read<PaginationResponse<TFilters>>(resolvedPath, {
          ...params,
          page: pageParam,
        }),
      initialPageParam: initialPage,
      getNextPageParam: (lastPage, _pages, lastPageParam) =>
        lastPageParam < lastPage.totalPages ? lastPageParam + 1 : undefined,
      getPreviousPageParam: (_lastPage, _pages, lastPageParam) =>
        lastPageParam > 1 ? lastPageParam - 1 : undefined,
    });
  }

  return usePagination as undefined extends TContext
    ? (
        paginationContext?: PaginationContext<TFilters, TContext>,
      ) => ReturnType<typeof usePagination>
    : (
        paginationContext: PaginationContext<TFilters, TContext>,
      ) => ReturnType<typeof usePagination>;
}
