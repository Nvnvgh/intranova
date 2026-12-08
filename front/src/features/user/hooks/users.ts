import { makeCreateListableHook } from '@/lib/hook/listable';
import type {
  UserProfileWritable,
  CreateUser,
  UserProfile,
  UserSensitiveUpdate,
  UserPasswordUpdate,
} from '../types';
import { apiPaths, queryKeys, type UserContext } from '../api';
import { makeReadSingleHook, makeUpdateSingleHook } from '@/lib/hook/single';

export const useCreateUser = makeCreateListableHook<CreateUser>({
  path: apiPaths.users,
  queryKey: queryKeys.users,
});

export const useUserProfile = makeReadSingleHook<UserProfile, UserContext>({
  path: apiPaths.userProfile,
  queryKey: queryKeys.userProfile,
});

export const useUpdateUserProfile = makeUpdateSingleHook<
  UserProfileWritable,
  UserContext
>({
  path: apiPaths.userProfile,
  queryKey: queryKeys.userProfile,
});

export const useUpdateUserSensitive = makeUpdateSingleHook<
  UserSensitiveUpdate | UserPasswordUpdate,
  UserContext
>({
  path: apiPaths.userSensitive,
  queryKey: queryKeys.userSensitive,
});
