export type MakeHookProps<TContext> = {
  path: string | ((context: TContext) => string);
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};

export type MakeIdentityHookProps<TContext> = {
  path: (identifier: string, context: TContext) => string;
  queryKey: readonly string[] | ((context: TContext) => readonly string[]);
};
