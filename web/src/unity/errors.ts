/**
 * 会话层错误：带稳定 `code`，便于界面直接展示而不解析 message。
 * 与 `CommandResult` 的 `code` 字段同口径（M10 §12、M11 §3）。
 */
export class SessionError extends Error {
  /** 稳定错误码（见 `config/app.ts` 的 `WEB_CODES` 或 bridge.json 的 errorCodes）。 */
  readonly code: string;

  /** 便于定位的附加说明（例如缺失的构建产物路径）。 */
  readonly detail?: string;

  constructor(code: string, message: string, detail?: string) {
    super(message);
    this.name = 'SessionError';
    this.code = code;
    if (detail !== undefined) {
      this.detail = detail;
    }
  }
}
