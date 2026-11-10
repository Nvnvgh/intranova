export type UserContext = {
  userId: string;
};

export const apiPaths = {
  users: '/users',
  userProfile: ({ userId }: UserContext) => `/users/${userId}/profile`,
  userAvatar: ({ userId }: UserContext) => `/users/${userId}/avatar`,
  userSensitive: ({ userId }: UserContext) => `/users/${userId}/sensitive`,
};

export const queryKeys = {
  users: ['users'],
  userProfile: ({ userId }: UserContext) =>
    [...queryKeys.users, userId, 'profile'] as const,
  userAvatar: ({ userId }: UserContext) =>
    [...queryKeys.users, userId, 'avatar'] as const,
  userSensitive: ({ userId }: UserContext) =>
    [...queryKeys.users, userId, 'sensitive'] as const,
};
