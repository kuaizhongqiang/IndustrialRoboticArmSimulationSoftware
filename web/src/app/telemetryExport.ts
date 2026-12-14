/**
 * 遥测导出落盘（M10 §6 导出 CSV、M11 §3 `telemetry.export` → `telemetry.data`）。
 *
 * 分工：
 * - 指令由控制栏发出（`telemetry.export` → `command.result` 只代表「已受理」）；
 * - 数据本体是 `telemetry.data` 分块事实，本模块负责**累积 → 拼接 → Blob → 下载**。
 *
 * 纪律（AGENTS.md AR-13）：WebGL 目标禁止 `System.IO` 直写与线程；产出字节流，
 * 由页面 `Blob` + `<a download>` 落盘。
 */
import { TELEMETRY_EXPORT_TIMEOUT_MS } from '../config/app';
import { SessionError } from '../unity/errors';

/** `telemetry.data` payload（M11 §3）。 */
export interface TelemetryChunkPayload {
  readonly chunkIndex: number;
  readonly chunkCount: number;
  readonly encoding: string;
  readonly bytes: string;
}

/** 装配结果：未完成 / 完成 / 失败。 */
export type ChunkOutcome =
  | { readonly done: false; readonly received: number; readonly total: number }
  | { readonly done: true; readonly text: string }
  | { readonly error: string };

/** 分块装配器：与到达顺序无关，重复索引幂等覆盖。 */
export interface ChunkAssembler {
  /** 推入一块；完成时返回拼接文本并自行复位。 */
  push(payload: unknown): ChunkOutcome;
  /** 复位（丢弃未完成的分块）。 */
  reset(): void;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }
  return value as Record<string, unknown>;
}

/** 结构校验 `telemetry.data` payload；非法返回 null。 */
export function parseTelemetryChunk(payload: unknown): TelemetryChunkPayload | null {
  const data = asRecord(payload);
  if (data === null) {
    return null;
  }
  const chunkIndex = data['chunkIndex'];
  const chunkCount = data['chunkCount'];
  const encoding = data['encoding'];
  const bytes = data['bytes'];
  if (
    typeof chunkIndex !== 'number' ||
    typeof chunkCount !== 'number' ||
    typeof encoding !== 'string' ||
    typeof bytes !== 'string'
  ) {
    return null;
  }
  if (!Number.isInteger(chunkIndex) || !Number.isInteger(chunkCount) || chunkCount < 1) {
    return null;
  }
  return { chunkIndex, chunkCount, encoding, bytes };
}

/**
 * 解码单块内容。
 *
 * @param chunk 已通过结构校验的分块
 * @returns UTF-8 文本
 * @throws SessionError 未知编码或 base64 非法
 */
export function decodeTelemetryChunk(chunk: TelemetryChunkPayload): string {
  const encoding = chunk.encoding.toLowerCase();
  if (encoding === 'base64') {
    let binary: string;
    try {
      binary = atob(chunk.bytes);
    } catch {
      throw new SessionError('invalid_chunk', 'base64 分块无法解码');
    }
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index += 1) {
      bytes[index] = binary.charCodeAt(index);
    }
    // ignoreBOM: true —— TextDecoder 默认会**吞掉** UTF-8 BOM，
    // 而 M08 §5.1 要求导出文件带 BOM（Excel 打开中文表头不乱码），故必须保留。
    return new TextDecoder('utf-8', { ignoreBOM: true }).decode(bytes);
  }
  if (encoding === 'utf8' || encoding === 'utf-8' || encoding === 'text' || encoding === 'csv') {
    return chunk.bytes;
  }
  throw new SessionError('unsupported_encoding', `未知分块编码：${chunk.encoding}`);
}

/** 创建装配器。 */
export function createChunkAssembler(): ChunkAssembler {
  let total = 0;
  const parts = new Map<number, string>();

  const reset = (): void => {
    total = 0;
    parts.clear();
  };

  return {
    push(payload: unknown): ChunkOutcome {
      const chunk = parseTelemetryChunk(payload);
      if (chunk === null) {
        reset();
        return { error: 'invalid_chunk' };
      }
      if (total !== 0 && total !== chunk.chunkCount) {
        reset();
        return { error: 'chunk_count_mismatch' };
      }
      let text: string;
      try {
        text = decodeTelemetryChunk(chunk);
      } catch (error) {
        reset();
        return { error: error instanceof SessionError ? error.code : 'invalid_chunk' };
      }
      total = chunk.chunkCount;
      parts.set(chunk.chunkIndex, text);
      if (parts.size < total) {
        return { done: false, received: parts.size, total };
      }
      const ordered = [...parts.entries()].sort(([left], [right]) => left - right).map(([, value]) => value);
      reset();
      return { done: true, text: ordered.join('') };
    },

    reset,
  };
}

/** 导出器依赖的最小会话（结构兼容 `UnitySession`）。 */
export interface TelemetryExportSession {
  on(type: string, handler: (payload: unknown) => void): () => void;
}

/** 导出器选项。 */
export interface TelemetryExporterOptions {
  readonly session: TelemetryExportSession;
  /** 落盘钩子，默认 `<a download>`；测试可注入。 */
  readonly download?: (blob: Blob, fileName: string) => void;
  /** 分块装配上限，默认 60 s。 */
  readonly timeoutMs?: number;
  /** 时间源，测试可注入。 */
  readonly now?: () => number;
  /** 失败上报（超时 / 非法分块）：不抛，交给界面提示。 */
  readonly onError?: (error: SessionError) => void;
  /** 下载回调：便于状态栏提示。 */
  readonly onDownload?: (fileName: string, byteLength: number) => void;
}

/** 导出器。 */
export interface TelemetryExporter {
  /** 订阅 `telemetry.data`，返回退订函数。 */
  attach(): () => void;
  /** 释放订阅与计时器。 */
  dispose(): void;
}

function pad2(value: number): string {
  return String(value).padStart(2, '0');
}

/** 默认文件名：`telemetry-YYYYMMDD-HHMMSS.csv`。 */
function defaultFileName(now: Date): string {
  const date = `${now.getFullYear()}${pad2(now.getMonth() + 1)}${pad2(now.getDate())}`;
  const time = `${pad2(now.getHours())}${pad2(now.getMinutes())}${pad2(now.getSeconds())}`;
  return `telemetry-${date}-${time}.csv`;
}

/** 默认落盘：Blob + `<a download>`（AR-13：不写文件系统）。 */
function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.rel = 'noopener';
  document.body.append(anchor);
  anchor.click();
  anchor.remove();
  window.setTimeout(() => {
    URL.revokeObjectURL(url);
  }, 0);
}

/** 创建导出落盘器。 */
export function createTelemetryExporter(options: TelemetryExporterOptions): TelemetryExporter {
  const assembler = createChunkAssembler();
  const timeoutMs = options.timeoutMs ?? TELEMETRY_EXPORT_TIMEOUT_MS;
  const now = options.now ?? (() => Date.now());
  const download = options.download ?? downloadBlob;
  let timer: number | null = null;
  let unsubscribe: (() => void) | null = null;
  let disposed = false;

  const clearTimer = (): void => {
    if (timer !== null) {
      globalThis.clearTimeout(timer);
      timer = null;
    }
  };

  const fail = (error: SessionError): void => {
    clearTimer();
    assembler.reset();
    options.onError?.(error);
  };

  const startDeadline = (): void => {
    clearTimer();
    timer = globalThis.setTimeout(() => {
      timer = null;
      fail(new SessionError('telemetry_timeout', `遥测分块 ${timeoutMs} ms 未收齐，已丢弃半截数据`));
    }, timeoutMs);
  };

  const handle = (payload: unknown): void => {
    if (disposed) {
      return;
    }
    const outcome = assembler.push(payload);
    if ('error' in outcome) {
      fail(new SessionError(outcome.error, `遥测分块被丢弃：${outcome.error}`));
      return;
    }
    if (outcome.done) {
      clearTimer();
      const fileName = defaultFileName(new Date(now()));
      const blob = new Blob([outcome.text], { type: 'text/csv;charset=utf-8' });
      download(blob, fileName);
      options.onDownload?.(fileName, blob.size);
      return;
    }
    if (outcome.received === 1) {
      startDeadline();
    }
  };

  return {
    attach(): () => void {
      if (disposed) {
        return () => {};
      }
      if (unsubscribe !== null) {
        return unsubscribe;
      }
      unsubscribe = options.session.on('telemetry.data', handle);
      return () => {
        unsubscribe?.();
        unsubscribe = null;
        clearTimer();
        assembler.reset();
      };
    },

    dispose(): void {
      disposed = true;
      unsubscribe?.();
      unsubscribe = null;
      clearTimer();
      assembler.reset();
    },
  };
}
