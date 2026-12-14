/**
 * 页面入口（M10 §2：`main.ts` 只做装配，不含业务逻辑）。
 *
 * 加载顺序：设计令牌 → 布局 → 组件样式；样式先于脚本执行，避免首帧无样式抖动。
 */
import './styles/tokens.css';
import './styles/layout.css';
import './styles/components.css';
import { bootstrapApp } from './app/bootstrap';

const root = document.getElementById('app');
if (root === null) {
  throw new Error('index.html 缺少 #app 根节点');
}

bootstrapApp(root);
