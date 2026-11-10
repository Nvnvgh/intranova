export function resolvePath<TContext>(
  url: string | ((context: TContext) => string),
  context: TContext,
) {
  return typeof url === 'function' ? url(context) : url;
}

export function resolveQueryKey<TContext>(
  queryKey: readonly string[] | ((context: TContext) => readonly string[]),
  context: TContext,
) {
  return typeof queryKey === 'function' ? queryKey(context) : queryKey;
}
