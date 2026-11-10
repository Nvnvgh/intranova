export type User = {
  id: string;
  userName: string;
  bio?: string;
  email: string;
  createdAt: string;
};

export type UserProfile = Pick<User, 'userName' | 'bio' | 'createdAt'>;

export type UserProfileWritable = Pick<UserProfile, 'userName' | 'bio'>;

export type UserSensitiveWritable = Pick<User, 'email'>;

type RequirePassword = { password: string };

export type CreateUser = UserProfileWritable &
  UserSensitiveWritable &
  RequirePassword;

export type UserSensitiveUpdate = Partial<UserSensitiveWritable> &
  RequirePassword;

export type UserPasswordUpdate = Partial<{ newPassword: string }> &
  RequirePassword;

export type UserAvatar = {
  avatar: File;
};
