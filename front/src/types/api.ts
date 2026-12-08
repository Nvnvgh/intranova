export type CreatedResource = { id: string };

export type ApiError = {
  code: string;
  message: string;
};

export type PaginationResponse<T> = {
  items: T[];
  totalPages: number;
  totalCount: number;
};

export type PaginationParams<TFilters extends Record<string, any>> = {
  perPage?: number;
  sort?: string;
  order?: 'asc' | 'desc';
} & TFilters;
