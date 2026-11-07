export type UserContext = {
  userId: string;
};

export const apiPaths = {
  userProfile: ({ userId }: UserContext) => `/users/${userId}/profile`,
};

export const queryKeys = {
  users: ['users'],
  userProfile: ({ userId }: UserContext) =>
    [...queryKeys.users, userId, 'profile'] as const,
};
