import { defineConfig } from 'vite';

/**
 * 产物是纯静态文件，可直接丢到任意静态托管（M10 §2）：
 * base 用相对路径，WebGL 产物（assets/WebGL）随之同目录发布。
 */
export default defineConfig({
  base: './',
  server: { port: 5173, strictPort: true },
  build: {
    outDir: 'dist',
    target: 'es2022',
    assetsDir: 'assets',
    sourcemap: false,
  },
});
