import { listingKey } from '@/config/query-keys';
import { apiClient } from '@/lib/api-client';
import {
  type CreatedResource,
  type PaginationParams,
  type PaginationResponse,
} from '@/types/api';
import {
  useInfiniteQuery,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';

function resolvePath<TContext>(
  path: string | ((context: TContext) => string),
  context: TContext,
) {
  return typeof path === 'function' ? path(context) : path;
}

function resolveQueryKey<TContext>(
  queryKey: readonly string[] | ((context: TContext) => readonly string[]),
  context: TContext,
) {
  return typeof queryKey === 'function' ? queryKey(context) : queryKey;
}

export type MakeCreateHookProps<TContext> = {
  path: string | ((context: TContext) => string);
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export function makeCreateHook<TData, TContext = undefined>({
  path,
  queryKey,
}: MakeCreateHookProps<TContext>) {
  function useCreate(context: TContext) {
    const resolvedPath = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);
    const queryClient = useQueryClient();
    return useMutation({
      mutationFn: async (data: TData) => {
        const response = await apiClient.post<CreatedResource>(
          resolvedPath,
          data,
        );
        return response.data;
      },
      onSuccess: async () => {
        await queryClient.invalidateQueries({
          queryKey: [...resolvedQueryKey, listingKey],
        });
      },
    });
  }

  return useCreate as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useCreate>
    : (context: TContext) => ReturnType<typeof useCreate>;
}

export type MakeReadHookProps<TContext> = {
  path: (id: string, context: TContext) => string;
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export function makeReadHook<TData, TContext = undefined>({
  path,
  queryKey,
}: MakeReadHookProps<TContext>) {
  function useRead(id: string, context: TContext) {
    const resolvedPath = path(id, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);
    return useQuery({
      queryKey: [...resolvedQueryKey, id],
      queryFn: async () => {
        const response = await apiClient.get<TData>(resolvedPath);
        return response.data;
      },
    });
  }

  return useRead as undefined extends TContext
    ? (id: string, context?: TContext) => ReturnType<typeof useRead>
    : (id: string, context: TContext) => ReturnType<typeof useRead>;
}

export type MakeUpdateHookProps<TContext> = {
  path: (id: string, context: TContext) => string;
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export function makeUpdateHook<TData, TContext = undefined>({
  path,
  queryKey,
}: MakeUpdateHookProps<TContext>) {
  function useUpdate(id: string, context: TContext) {
    const resolvedPath = path(id, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);
    const queryClient = useQueryClient();
    return useMutation({
      mutationFn: async (data: TData) => {
        const response = await apiClient.patch<TData>(resolvedPath, data);
        return response.data;
      },
      onSuccess: async () => {
        await Promise.all([
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, id],
          }),
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, listingKey],
          }),
        ]);
      },
    });
  }

  return useUpdate as undefined extends TContext
    ? (id: string, context?: TContext) => ReturnType<typeof useUpdate>
    : (id: string, context: TContext) => ReturnType<typeof useUpdate>;
}

export type MakeDeleteHookProps<TContext> = {
  path: (id: string, context: TContext) => string;
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export function makeDeleteHook<TContext = undefined>({
  path,
  queryKey,
}: MakeDeleteHookProps<TContext>) {
  function useDelete(id: string, context: TContext) {
    const resolvedPath = path(id, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);
    const queryClient = useQueryClient();
    return useMutation({
      mutationFn: async () => {
        const response = await apiClient.delete<unknown>(resolvedPath);
        return response.data;
      },
      onSuccess: async () => {
        await Promise.all([
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, id],
          }),
          queryClient.invalidateQueries({
            queryKey: [...resolvedQueryKey, listingKey],
          }),
        ]);
      },
    });
  }

  return useDelete as undefined extends TContext
    ? (id: string, context?: TContext) => ReturnType<typeof useDelete>
    : (id: string, context: TContext) => ReturnType<typeof useDelete>;
}

export type MakeListingHookProps<TContext> = {
  path: string | ((context: TContext) => string);
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export function makeListingHook<TData, TContext = undefined>({
  path,
  queryKey,
}: MakeListingHookProps<TContext>) {
  function useListing(context: TContext) {
    const resolvedPath = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);
    return useQuery({
      queryKey: [...resolvedQueryKey, listingKey],
      queryFn: async () => {
        const response = await apiClient.get<TData[]>(resolvedPath);
        return response.data;
      },
    });
  }

  return useListing as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useListing>
    : (context: TContext) => ReturnType<typeof useListing>;
}

export type MakeInfiniteListingHookProps<TContext> = {
  path: string | ((context: TContext) => string);
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

type InfiniteListingHookProps<
  TContext,
  TFilters extends Record<string, any>,
> = {
  params?: PaginationParams<TFilters>;
  initialPage?: number;
} & (undefined extends TContext
  ? { context?: TContext }
  : { context: TContext });

export function makeInfiniteListingHook<
  TData,
  TContext = undefined,
  TFilters extends Record<string, any> = {},
>({ path, queryKey }: MakeInfiniteListingHookProps<TContext>) {
  function useInfiniteListing({
    initialPage = 1,
    params,
    context,
  }: InfiniteListingHookProps<TContext, TFilters>) {
    const resolvedPath = resolvePath(path, context as TContext);
    const resolvedQueryKey = resolveQueryKey(queryKey, context as TContext);
    return useInfiniteQuery({
      queryKey: [...resolvedQueryKey, listingKey, params, initialPage],
      queryFn: async ({ pageParam }) => {
        const response = await apiClient.get<PaginationResponse<TData>>(
          resolvedPath,
          {
            params: { ...params, page: pageParam },
          },
        );
        return response.data;
      },
      initialPageParam: initialPage,
      getNextPageParam: (lastPage, _pages, lastPageParam) =>
        lastPageParam < lastPage.totalPages ? lastPageParam + 1 : undefined,
      getPreviousPageParam: (_lastPage, _pages, lastPageParam) =>
        lastPageParam > 1 ? lastPageParam - 1 : undefined,
    });
  }

  return useInfiniteListing;
}
