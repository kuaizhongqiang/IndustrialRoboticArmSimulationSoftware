import { afterEach, describe, expect, it, vi } from 'vitest';
import { TELEMETRY_EXPORT_TIMEOUT_MS } from '../src/config/app';
import {
  createChunkAssembler,
  createTelemetryExporter,
  decodeTelemetryChunk,
  type TelemetryChunkPayload,
} from '../src/app/telemetryExport';

function chunk(part: string, chunkIndex: number, chunkCount: number, encoding = 'utf8'): unknown {
  return { chunkIndex, chunkCount, encoding, bytes: part };
}

function base64(text: string): string {
  const bytes = new TextEncoder().encode(text);
  let binary = '';
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }
  return btoa(binary);
}

describe('telemetry.data 分块解码', () => {
  it('utf8 编码原样返回', () => {
    const payload = chunk('time_s,frame_index\r\n', 0, 1) as TelemetryChunkPayload;
    expect(decodeTelemetryChunk(payload)).toBe('time_s,frame_index\r\n');
  });

  it('base64 编码按 UTF-8 解码（中文表头不乱码）', () => {
    const payload = chunk(base64('# 机器人\r\ntime_s\r\n'), 0, 1, 'base64') as TelemetryChunkPayload;
    expect(decodeTelemetryChunk(payload)).toBe('# 机器人\r\ntime_s\r\n');
  });

  it('base64 分块首块带 BOM 时保留 BOM（M08 §5.1：Excel 打开中文不乱码）', () => {
    const payload = chunk(base64('\uFEFFtime_s,frame_index\r\n'), 0, 1, 'base64') as TelemetryChunkPayload;
    expect(decodeTelemetryChunk(payload).charCodeAt(0)).toBe(0xfeff);
  });
});

describe('遥测分块装配', () => {
  it('按 chunkIndex 升序拼接，与到达顺序无关', () => {
    const assembler = createChunkAssembler();

    expect(assembler.push(chunk('B', 2, 3))).toEqual({ done: false, received: 1, total: 3 });
    expect(assembler.push(chunk('A', 1, 3))).toEqual({ done: false, received: 2, total: 3 });
    expect(assembler.push(chunk('C', 3, 3))).toEqual({ done: true, text: 'ABC' });
  });

  it('同一 chunkIndex 重复到达时幂等覆盖', () => {
    const assembler = createChunkAssembler();

    assembler.push(chunk('old', 1, 2));
    assembler.push(chunk('new', 1, 2));

    expect(assembler.push(chunk('B', 2, 2))).toEqual({ done: true, text: 'newB' });
  });

  it('chunkCount 前后不一致报错并丢弃', () => {
    const assembler = createChunkAssembler();

    assembler.push(chunk('A', 1, 2));

    expect(assembler.push(chunk('B', 2, 5))).toEqual({ error: 'chunk_count_mismatch' });
  });

  it('非法载荷报错（缺字段 / 未知编码）', () => {
    const assembler = createChunkAssembler();

    expect(assembler.push({ chunkIndex: 1 })).toEqual({ error: 'invalid_chunk' });
    expect(assembler.push(chunk('x', 1, 1, 'gzip'))).toEqual({ error: 'unsupported_encoding' });
  });
});

describe('遥测导出落盘（Blob 下载，AR-13 禁文件直写）', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  function createHarness() {
    const handlers = new Map<string, Set<(payload: unknown) => void>>();
    const session = {
      on(type: string, handler: (payload: unknown) => void) {
        const set = handlers.get(type) ?? new Set<(payload: unknown) => void>();
        handlers.set(type, set);
        set.add(handler);
        return () => {
          set.delete(handler);
        };
      },
    };
    const downloads: { fileName: string; type: string; blob: Blob }[] = [];
    const errors: string[] = [];
    const exporter = createTelemetryExporter({
      session,
      download: (blob, fileName) => {
        downloads.push({ fileName, type: blob.type, blob });
      },
      onError: (error) => {
        errors.push(error.code);
      },
    });
    return {
      exporter,
      errors,
      emit(payload: unknown) {
        for (const handler of handlers.get('telemetry.data') ?? []) {
          handler(payload);
        }
      },
      downloads,
    };
  }

  it('分块齐后拼成 Blob 并交给下载（文件名 .csv）', async () => {
    const harness = createHarness();
    harness.exporter.attach();

    harness.emit(chunk('time_s,', 1, 2));
    harness.emit(chunk('frame_index\r\n', 2, 2));

    expect(harness.downloads).toHaveLength(1);
    const file = harness.downloads[0];
    expect(file?.fileName.endsWith('.csv')).toBe(true);
    expect(file?.type).toContain('text/csv');
    await expect(file?.blob.text()).resolves.toBe('time_s,frame_index\r\n');
  });

  it('base64 分块首块带 BOM 时最终 Blob 文本以 U+FEFF 开头', async () => {
    const harness = createHarness();
    harness.exporter.attach();

    harness.emit(chunk(base64('\uFEFFtime_s\r\n'), 1, 1, 'base64'));

    const file = harness.downloads[0];
    // 注意：Blob.text() 按规范会再剥一次 BOM，故只能验字节（EF BB BF）。
    const bytes = new Uint8Array(await file!.blob.arrayBuffer());
    expect([...bytes.slice(0, 3)]).toEqual([0xef, 0xbb, 0xbf]);
  });

  it('分块超时上报 telemetry_timeout 且不下载', () => {
    vi.useFakeTimers();
    const harness = createHarness();
    harness.exporter.attach();

    harness.emit(chunk('time_s,', 1, 3));
    vi.advanceTimersByTime(TELEMETRY_EXPORT_TIMEOUT_MS);

    expect(harness.errors).toEqual(['telemetry_timeout']);
    expect(harness.downloads).toHaveLength(0);
  });

  it('detach 后不再接收分块', () => {
    const harness = createHarness();
    const detach = harness.exporter.attach();

    detach();
    harness.emit(chunk('a', 1, 1));

    expect(harness.downloads).toHaveLength(0);
  });
});
