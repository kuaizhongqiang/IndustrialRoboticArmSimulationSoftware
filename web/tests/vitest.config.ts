import { defineConfig } from 'vitest/config';

/**
 * 纯逻辑测试（M10 §2：Vitest 只测状态机/超时/回执，不测渲染）。
 * 在 web/ 目录下执行：npm test（等价 npx vitest run --config tests/vitest.config.ts）。
 */
export default defineConfig({
  test: {
    environment: 'node',
    include: ['tests/**/*.test.ts'],
    restoreMocks: true,
  },
});
