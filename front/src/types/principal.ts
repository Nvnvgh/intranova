export type Principal =
  | { kind: 'single'; id: string }
  | { kind: 'group'; id: string };
