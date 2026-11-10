import { apiPaths, queryKeys, type UserContext } from '../api';
import { makeDeleteSingleHook, makePutSingleHook } from '@/lib/hook/single';
import type { UserAvatar } from '../types';

export const useUpdateAvatar = makePutSingleHook<UserAvatar, UserContext>({
  path: apiPaths.userAvatar,
  queryKey: queryKeys.userAvatar,
});

export const useDeleteAvatar = makeDeleteSingleHook<UserContext>({
  path: apiPaths.userAvatar,
  queryKey: queryKeys.userAvatar,
});
