import axios, { type AxiosRequestConfig } from 'axios';

const httpClient = axios.create({
  baseURL: import.meta.env.VITE_API_URL?.trim() || '/api',
  timeout: 15000,
});

async function httpCreate<TRes = any, TReq = any>(
  path: string,
  data: TReq,
  config?: AxiosRequestConfig,
) {
  const response = await httpClient.post<TRes>(path, data, config);
  return response.data;
}

async function httpRead<TRes = any, TParams = any>(
  path: string,
  params?: TParams,
  config?: AxiosRequestConfig,
) {
  const response = await httpClient.get<TRes>(path, { ...config, params });
  return response.data;
}

async function httpUpdate<TRes = any, TReq = any>(
  path: string,
  data: TReq,
  config?: AxiosRequestConfig,
) {
  const response = await httpClient.patch<TRes>(path, data, config);
  return response.data;
}

async function httpPut<TRes = any, TReq = any>(path: string, data: TReq) {
  const response = await httpClient.putForm<TRes>(path, data);
  return response.data;
}

async function httpDelete<TRes = any>(path: string) {
  const response = await httpClient.delete<TRes>(path);
  return response.data;
}

export const apiClient = {
  create: httpCreate,
  read: httpRead,
  update: httpUpdate,
  put: httpPut,
  delete: httpDelete,
} as const;

export function isApiStatus(error: unknown, status: number): boolean {
  return axios.isAxiosError(error) && error.response?.status === status;
}

export function getApiError(error: unknown, fallback: string): string {
  if (!axios.isAxiosError(error)) return fallback;

  switch (error.response?.status) {
    case 400:
      return 'Проверьте введённые данные и попробуйте снова.';
    case 403:
      return 'У вашей учётной записи нет доступа к этому действию.';
    case 404:
      return 'Запись больше недоступна.';
    case 502:
    case 503:
    case 504:
    case undefined:
      return 'Не удалось связаться с сервером. Попробуйте ещё раз.';
    default:
      return fallback;
  }
}
