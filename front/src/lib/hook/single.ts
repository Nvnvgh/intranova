import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { resolvePath, resolveQueryKey } from './hook.shared';
import type { MakeHookProps } from './hook.types';
import { apiClient } from '@/lib/api-client';

export type MakeCreateSingleHook<TContext> = MakeHookProps<TContext>;

export function makeCreateSingleHook<
  TReq,
  TContext = undefined,
  TRes = unknown,
>({ path, queryKey }: MakeCreateSingleHook<TContext>) {
  function useCreate(context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.create<TRes>(resolvedUrl, data),
      onSuccess: () =>
        queryClient.invalidateQueries({
          queryKey: resolvedQueryKey,
        }),
    });
  }

  return useCreate as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useCreate>
    : (context: TContext) => ReturnType<typeof useCreate>;
}

export type MakeReadSingleHook<TContext> = MakeHookProps<TContext>;

export function makeReadSingleHook<TRes, TContext = undefined>({
  path,
  queryKey,
}: MakeReadSingleHook<TContext>) {
  function useRead(context: TContext) {
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useQuery({
      queryKey: resolvedQueryKey,
      queryFn: () => apiClient.read<TRes>(resolvedUrl),
    });
  }

  return useRead as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useRead>
    : (context: TContext) => ReturnType<typeof useRead>;
}

export type MakeUpdateSingleHook<TContext> = MakeHookProps<TContext>;

export function makeUpdateSingleHook<
  TReq,
  TContext = undefined,
  TRes = unknown,
>({ path, queryKey }: MakeUpdateSingleHook<TContext>) {
  function useUpdate(context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.update<TRes>(resolvedUrl, data),
      onSuccess: () =>
        queryClient.invalidateQueries({
          queryKey: resolvedQueryKey,
        }),
    });
  }

  return useUpdate as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useUpdate>
    : (context: TContext) => ReturnType<typeof useUpdate>;
}

export type MakePutSingleHook<TContext> = MakeHookProps<TContext>;

export function makePutSingleHook<TReq, TContext = undefined, TRes = unknown>({
  path,
  queryKey,
}: MakePutSingleHook<TContext>) {
  function usePut(context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: (data: TReq) => apiClient.put<TRes>(resolvedUrl, data),
      onSuccess: () =>
        queryClient.invalidateQueries({
          queryKey: resolvedQueryKey,
        }),
    });
  }

  return usePut as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof usePut>
    : (context: TContext) => ReturnType<typeof usePut>;
}

export type MakeDeleteSingleHook<TContext> = MakeHookProps<TContext>;

export function makeDeleteSingleHook<TContext = undefined, TRes = unknown>({
  path,
  queryKey,
}: MakeDeleteSingleHook<TContext>) {
  function useDelete(context: TContext) {
    const queryClient = useQueryClient();
    const resolvedUrl = resolvePath(path, context);
    const resolvedQueryKey = resolveQueryKey(queryKey, context);

    return useMutation({
      mutationFn: () => apiClient.delete<TRes>(resolvedUrl),
      onSuccess: () =>
        queryClient.invalidateQueries({
          queryKey: resolvedQueryKey,
        }),
    });
  }

  return useDelete as undefined extends TContext
    ? (context?: TContext) => ReturnType<typeof useDelete>
    : (context: TContext) => ReturnType<typeof useDelete>;
}
