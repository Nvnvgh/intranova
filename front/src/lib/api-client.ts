import axios from 'axios';

const httpClient = axios.create({
  baseURL: import.meta.env.VITE_API_URL,

  // withXSRFToken: true,
  // xsrfCookieName: 'XSRF-TOKEN',
  // xsrfHeaderName: 'X-XSRF-TOKEN',
});

async function httpCreate<TRes = any, TReq = any>(path: string, data: TReq) {
  const response = await httpClient.post<TRes>(path, data);
  return response.data;
}

async function httpRead<TRes = any, TParams = any>(
  path: string,
  params?: TParams,
) {
  const response = await httpClient.get<TRes>(path, { params });
  return response.data;
}

async function httpUpdate<TRes = any, TReq = any>(path: string, data: TReq) {
  const response = await httpClient.patch<TRes>(path, data);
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
