import { makeReadSingleHook } from '@/lib/hook/single';
import type { Profile, ProfileWritable } from '../types';
import { apiPaths, queryKeys, type UserContext } from '../api';

export const useProfile = makeReadSingleHook<Profile, UserContext>({
  path: apiPaths.userProfile,
  queryKey: queryKeys.userProfile,
});

export const useUpdateProfile = makeReadSingleHook<
  ProfileWritable,
  UserContext
>({
  path: apiPaths.userProfile,
  queryKey: queryKeys.userProfile,
});
