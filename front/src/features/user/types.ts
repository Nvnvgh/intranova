export type Profile = {
  userName: string;
  displayName?: string;
  about: string;
};

export type ProfileWritable = Pick<Profile, 'displayName' | 'about'>;
