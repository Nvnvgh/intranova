import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { defineConfig, loadEnv } from 'vite';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'INTRANOVA_');

  return {
    plugins: [react()],
    resolve: {
      alias: {
        '@': fileURLToPath(new URL('./src', import.meta.url)),
      },
    },
    server: {
      host: '127.0.0.1',
      strictPort: true,
      proxy: {
        '^/api/(auth|users)(?:[/?]|$)':
          env.INTRANOVA_IDENTITY_URL || 'http://127.0.0.1:8081',
        '^/api/tickets(?:[/?]|$)':
          env.INTRANOVA_SUPPORT_URL || 'http://127.0.0.1:8082',
        '^/api/notifications(?:[/?]|$)':
          env.INTRANOVA_NOTIFICATION_URL || 'http://127.0.0.1:8083',
        '^/api/jobs(?:[/?]|$)':
          env.INTRANOVA_WORKER_URL || 'http://127.0.0.1:8084',
        '/hubs': {
          target: env.INTRANOVA_NOTIFICATION_URL || 'http://127.0.0.1:8083',
          ws: true,
        },
      },
    },
  };
});
