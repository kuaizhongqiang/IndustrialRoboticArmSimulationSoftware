/**
 * UnitySession：页面与引擎之间的唯一会话入口（M10 §12、M11 §1）。
 *
 * 页面宿主契约（`window.__roboBridge`，M11 §1「页面宿主名」）：
 * - `send(type, payload, id?)`：页面 → 引擎。宿主负责封 JSON 信封并用
 *   `SendMessage('Bridge', 'OnBridgeMessage', json)` 送进引擎（单入口，M11 §1）。
 * - `receive(json)`：引擎 → 页面。宿主把**原始 JSON 信封字符串**交给它；本层负责
 *   严格校验与计数（M11 §2：八类畸形整条丢弃）。宿主未提供时由本层安装。
 * - `on(type, handler)`：兼容分支——宿主自行解析信封时按 type 分发。
 * - `attach(instance)`：可选；`loader.ts` 创建 Unity 实例后回传，宿主据此取得
 *   `SendMessage` 目标。
 *
 * 三条纪律：
 * 1. 就绪唯一判据是 `boot.ready`，页面不自行推断；
 * 2. 命令必带全局唯一 id `<clientId>:<seq>`，等 `command.result` 才 resolve
 *    （禁止乐观更新）；15 s 超时 → 「引擎无响应」+ 快照标「停更」；
 * 3. 页面宿主缺失时 `console.warn` 一次后丢弃，不抛（M11 §5 pageHostMissing）。
 */
import { MESSAGE_META, PROTOCOL_VERSION } from '../../contracts/index';
import type { CommandResult, Envelope, MessageMeta, MessageType } from '../../contracts/index';
import { COMMAND_TIMEOUT_MS, WEB_BUILD_ID, WEB_CAPABILITIES, WEB_CODES } from '../config/app';
import { EMPTY_BRIDGE_STATS } from '../stores/state';
import type { BridgeStats, SessionStore, StateSnapshot } from '../stores/state';
import { SessionError } from './errors';

/** 页面宿主（`window.__roboBridge`）的形状，见文件头契约。 */
export interface BridgeHost {
  /** 页面 → 引擎；宿主封信封并 SendMessage 到 `Bridge.OnBridgeMessage`。 */
  send(type: string, payload: unknown, id?: string): void;
  /** 引擎 → 页面：原始 JSON 信封字符串（宿主提供或本层安装）。 */
  receive?(json: string): void;
  /** 引擎 → 页面：宿主已解析信封时按 type 分发。 */
  on?(type: string, handler: (envelope: unknown) => void): () => void;
  /** loader 创建 Unity 实例后回传。 */
  attach?(instance: unknown): void;
}

/** 会话接口（M10 §12，另加 loader 回传实例的 `attachInstance`）。 */
export interface UnitySession {
  /** 引擎是否就绪（收到 `boot.ready` 且链路正常）。 */
  readonly ready: boolean;
  /** 绑定宿主并进入等待握手；宿主缺失时只告警，不抛。 */
  start(): Promise<void>;
  /** 释放订阅、拒绝未完成命令。 */
  dispose(): void;
  /** 发一条无回执语义的消息（事实类 / 幂等期望值）。 */
  send(type: string, payload: unknown, id?: string): void;
  /** 发命令并等 `command.result`；超时 reject。 */
  sendCommand(type: string, payload: unknown, timeoutMs?: number): Promise<CommandResult>;
  /** 订阅引擎下发消息的 payload；返回取消订阅函数。 */
  on(type: string, handler: (payload: unknown) => void): () => void;
  /** loader 创建 Unity 实例后回传（宿主 `attach` 的目标）。 */
  attachInstance(instance: unknown): void;
}

/**
 * 构造参数。
 * `host` 省略时兜底读 `window.__roboBridge`；显式 `null` 表示"宿主缺失"（不再兜底）。
 */
export interface UnitySessionOptions {
  readonly store: SessionStore;
  readonly host?: BridgeHost | null;
  /** 客户端标识，参与 `<clientId>:<seq>`；省略时随机生成。 */
  readonly clientId?: string;
  /** 命令超时，默认 15 s（M10 §6）。 */
  readonly commandTimeoutMs?: number;
}

/** 本层必接的内置消息（视图是否订阅都要处理）。 */
const BUILT_IN_TYPES = ['boot.ready', 'state.snapshot', 'command.result', 'error.report'] as const;

interface PendingCommand {
  readonly resolve: (result: CommandResult) => void;
  readonly reject: (error: SessionError) => void;
  readonly timer: number;
}

function defaultClientId(): string {
  return `web-${Math.random().toString(36).slice(2, 10)}`;
}

function resolveGlobalHost(): BridgeHost | null {
  if (typeof window === 'undefined') {
    return null;
  }
  return window.__roboBridge ?? null;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }
  return value as Record<string, unknown>;
}

function asNumberArray(value: unknown): number[] | null {
  if (!Array.isArray(value)) {
    return null;
  }
  const numbers: number[] = [];
  for (const item of value) {
    if (typeof item !== 'number') {
      return null;
    }
    numbers.push(item);
  }
  return numbers;
}

function asBridgeStats(value: unknown): BridgeStats {
  const data = asRecord(value);
  if (data === null) {
    return EMPTY_BRIDGE_STATS;
  }
  const pick = (key: keyof BridgeStats): number => {
    const raw = data[key];
    return typeof raw === 'number' ? raw : 0;
  };
  return {
    sent: pick('sent'),
    dropped: pick('dropped'),
    malformed: pick('malformed'),
    unknown: pick('unknown'),
    unattached: pick('unattached'),
  };
}

/** 严格解析 `state.snapshot` payload；缺关键字段返回 null（不拿 0 冒充，M11 §5）。 */
function asStateSnapshot(payload: unknown): StateSnapshot | null {
  const data = asRecord(payload);
  if (data === null) {
    return null;
  }
  const robot = asRecord(data['robot']);
  if (robot === null) {
    return null;
  }
  const tcp = asRecord(robot['tcp']);
  const jointsDeg = asNumberArray(robot['jointsDeg']);
  const velocities = asNumberArray(robot['velocities']);
  const torques = asNumberArray(robot['torques']);
  if (tcp === null || jointsDeg === null || velocities === null || torques === null) {
    return null;
  }
  const { phase, frameIndex, simTime, paused, timeScale } = data;
  const robotId = robot['robotId'];
  if (
    typeof phase !== 'string' ||
    typeof frameIndex !== 'number' ||
    typeof simTime !== 'number' ||
    typeof paused !== 'boolean' ||
    typeof timeScale !== 'number' ||
    typeof robotId !== 'number'
  ) {
    return null;
  }
  const tcpNumber = (key: string): number | null => {
    const raw = tcp[key];
    return typeof raw === 'number' ? raw : null;
  };
  const xMm = tcpNumber('xMm');
  const yMm = tcpNumber('yMm');
  const zMm = tcpNumber('zMm');
  const rxDeg = tcpNumber('rxDeg');
  const ryDeg = tcpNumber('ryDeg');
  const rzDeg = tcpNumber('rzDeg');
  if (xMm === null || yMm === null || zMm === null || rxDeg === null || ryDeg === null || rzDeg === null) {
    return null;
  }
  return {
    phase,
    frameIndex,
    simTime,
    paused,
    timeScale,
    robot: {
      robotId,
      jointsDeg,
      velocities,
      torques,
      tcp: {
        xMm,
        yMm,
        zMm,
        rxDeg,
        ryDeg,
        rzDeg,
        toolName: typeof tcp['toolName'] === 'string' ? tcp['toolName'] : '',
      },
    },
    bridge: asBridgeStats(data['bridge']),
  };
}

class UnitySessionImpl implements UnitySession {
  private readonly store: SessionStore;
  private readonly clientId: string;
  private readonly commandTimeoutMs: number;
  /** 注入的宿主：`undefined` 表示兜底读 window，`null` 表示明确缺失。 */
  private readonly hostOption: BridgeHost | null | undefined;
  private readonly handlers = new Map<string, Set<(payload: unknown) => void>>();
  private readonly pending = new Map<string, PendingCommand>();
  private readonly expectations = new Map<string, unknown>();
  private readonly hostUnsubscribers = new Map<string, () => void>();
  private readonly hostTypes = new Set<string>();
  /** 已处理过的消息对象引用，避免多类型订阅导致同一条消息重复计数。 */
  private readonly seenMessages = new WeakSet<object>();

  private host: BridgeHost | null = null;
  private sequence = 0;
  private disposed = false;
  private warnedHostMissing = false;
  private ownsReceive = false;
  private helloSent = false;

  constructor(options: UnitySessionOptions) {
    this.store = options.store;
    this.clientId = options.clientId ?? defaultClientId();
    this.commandTimeoutMs = options.commandTimeoutMs ?? COMMAND_TIMEOUT_MS;
    this.hostOption = options.host;
  }

  get ready(): boolean {
    return this.isReady();
  }

  async start(): Promise<void> {
    if (this.disposed) {
      return;
    }
    if (this.host === null) {
      const resolved = this.resolveHost();
      if (resolved === null) {
        this.warnHostMissingOnce();
        this.store.set({ link: 'unattached' });
        return;
      }
      this.wireHost(resolved);
    }
    this.store.set({ link: this.isReady() ? 'ready' : 'waiting' });
  }

  attachInstance(instance: unknown): void {
    if (this.disposed) {
      return;
    }
    if (this.host === null) {
      const resolved = this.resolveHost();
      if (resolved === null) {
        this.warnHostMissingOnce();
        this.store.set({ link: 'unattached' });
        return;
      }
      this.wireHost(resolved);
    }
    const host = this.host;
    if (host === null) {
      return;
    }
    if (typeof host.attach === 'function') {
      try {
        host.attach(instance);
      } catch (error) {
        console.error('[M10] 桥宿主 attach 失败', error);
      }
    }
    this.announceHello();
    this.store.set({ link: this.isReady() ? 'ready' : 'waiting' });
  }

  send(type: string, payload: unknown, id?: string): void {
    if (this.disposed) {
      return;
    }
    const meta = MESSAGE_META[type as MessageType] as MessageMeta | undefined;
    if (meta === undefined) {
      this.count({ unknown: 1 });
      console.warn(`[M10] 未知消息类型被丢弃：${type}`);
      return;
    }
    if (meta.kind === 'idempotent' && !this.isReady()) {
      this.queueExpectation(type, payload);
      return;
    }
    this.emit(type, payload, id);
  }

  sendCommand(type: string, payload: unknown, timeoutMs: number = this.commandTimeoutMs): Promise<CommandResult> {
    if (this.disposed) {
      return Promise.reject(new SessionError(WEB_CODES.sessionDisposed, '会话已释放'));
    }
    const meta = MESSAGE_META[type as MessageType] as MessageMeta | undefined;
    if (meta === undefined || meta.kind !== 'command') {
      return Promise.reject(new SessionError(WEB_CODES.invalidCommand, `不是命令类型：${type}`));
    }
    if (meta.resultType !== 'command.result') {
      return Promise.reject(
        new SessionError(
          WEB_CODES.unsupportedResultType,
          `${type} 的回执是 ${meta.resultType ?? '无'}（不带 id，无法按 id 关联），请改用 send() + on()`,
        ),
      );
    }
    if (!this.isReady() || this.host === null) {
      this.count({ dropped: 1 });
      return Promise.reject(new SessionError(WEB_CODES.bridgeNotReady, '引擎未就绪：命令已丢弃（M11 §5）'));
    }
    const id = this.nextId();
    return new Promise<CommandResult>((resolve, reject) => {
      const timer = globalThis.setTimeout(() => {
        this.pending.delete(id);
        this.count({ dropped: 1 });
        this.store.set({ link: 'lost', stale: this.store.get().snapshot !== undefined });
        reject(
          new SessionError(WEB_CODES.engineUnresponsive, `引擎无响应：${type} 命令 ${timeoutMs} ms 未收到回执`),
        );
      }, timeoutMs);
      this.pending.set(id, { resolve, reject, timer });
      this.emit(type, payload, id);
    });
  }

  on(type: string, handler: (payload: unknown) => void): () => void {
    const set = this.handlers.get(type) ?? new Set<(payload: unknown) => void>();
    this.handlers.set(type, set);
    set.add(handler);
    this.wireHostType(type);
    return () => {
      set.delete(handler);
      if (set.size === 0) {
        this.handlers.delete(type);
      }
    };
  }

  dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    for (const unsubscribe of [...this.hostUnsubscribers.values()]) {
      try {
        unsubscribe();
      } catch (error) {
        console.warn('[M10] 桥注销失败', error);
      }
    }
    this.hostUnsubscribers.clear();
    this.hostTypes.clear();
    for (const [id, pending] of [...this.pending]) {
      globalThis.clearTimeout(pending.timer);
      pending.reject(new SessionError(WEB_CODES.sessionDisposed, '会话已释放，命令未完成'));
      this.pending.delete(id);
    }
    this.handlers.clear();
    this.expectations.clear();
    if (this.ownsReceive && this.host !== null) {
      delete this.host.receive;
    }
  }

  private resolveHost(): BridgeHost | null {
    return this.hostOption !== undefined ? this.hostOption : resolveGlobalHost();
  }

  /**
   * 绑定宿主：优先用宿主自带的 `receive`（原始 JSON，本层才能计数畸形/未知），
   * 其次用宿主的 `on`（宿主自行解析），最后本层安装 `receive`。
   */
  private wireHost(host: BridgeHost): void {
    this.host = host;
    if (typeof host.receive === 'function') {
      return;
    }
    if (typeof host.on === 'function') {
      // 同时订阅契约表中**全部**类型：畸形信封可能属命令类型（如 sim.step），
      // M11 §2 要求不论方向一律丢弃并计 malformed，不能因未订阅而漏计。
      const types = new Set<string>(BUILT_IN_TYPES);
      for (const type of Object.keys(MESSAGE_META)) {
        types.add(type);
      }
      for (const type of types) {
        this.wireHostType(type);
      }
      return;
    }
    host.receive = (json: string) => {
      this.receiveJson(json);
    };
    this.ownsReceive = true;
  }

  private wireHostType(type: string): void {
    const host = this.host;
    if (host === null || typeof host.on !== 'function' || this.hostTypes.has(type)) {
      return;
    }
    this.hostTypes.add(type);
    this.hostUnsubscribers.set(
      type,
      host.on(type, (envelope) => {
        this.handleIncoming(envelope);
      }),
    );
  }

  private announceHello(): void {
    if (this.helloSent) {
      return;
    }
    this.helloSent = true;
    this.emit('bridge.hello', {
      protocol: 'robo-bridge',
      buildId: WEB_BUILD_ID,
      capabilities: [...WEB_CAPABILITIES],
    });
  }

  private nextId(): string {
    this.sequence += 1;
    return `${this.clientId}:${this.sequence}`;
  }

  private isReady(): boolean {
    const state = this.store.get();
    return state.status === 'ready' && state.link === 'ready';
  }

  /** 发送并计数；宿主抛错只记 dropped，不打断调用方。 */
  private emit(type: string, payload: unknown, id?: string): void {
    const host = this.host;
    if (host === null) {
      this.warnHostMissingOnce();
      this.count({ unattached: 1 });
      return;
    }
    try {
      if (id === undefined) {
        host.send(type, payload);
      } else {
        host.send(type, payload, id);
      }
      this.count({ sent: 1 });
    } catch (error) {
      this.count({ dropped: 1 });
      console.error(`[M10] 桥发送失败：${type}`, error);
    }
  }

  private queueExpectation(type: string, payload: unknown): void {
    const previous = this.expectations.get(type);
    if (previous !== undefined && JSON.stringify(previous) === JSON.stringify(payload)) {
      return;
    }
    this.expectations.set(type, payload);
  }

  private flushExpectations(): void {
    if (this.expectations.size === 0) {
      return;
    }
    const queued = [...this.expectations].sort(([left], [right]) => (left < right ? -1 : 1));
    this.expectations.clear();
    for (const [type, payload] of queued) {
      this.emit(type, payload);
    }
  }

  private receiveJson(json: string): void {
    if (this.disposed) {
      return;
    }
    if (typeof json !== 'string' || json.length === 0) {
      this.count({ malformed: 1 });
      return;
    }
    let parsed: unknown;
    try {
      parsed = JSON.parse(json);
    } catch {
      this.count({ malformed: 1 });
      return;
    }
    this.handleIncoming(parsed);
  }

  /** 严格校验信封（M11 §2）：畸形整条丢弃并计数，未知 type 单独计数。 */
  private handleIncoming(raw: unknown): void {
    if (this.disposed) {
      return;
    }
    // 同一消息可能经多个 type 订阅分发到本方法（畸形消息无可靠 type 时尤甚），
    // 用引用去重保证「一条消息只计一次」（M11 §2 整条丢弃计数）。
    if (typeof raw === 'object' && raw !== null) {
      if (this.seenMessages.has(raw)) {
        return;
      }
      this.seenMessages.add(raw);
    }
    const envelope = this.asEnvelope(raw);
    if (envelope === null) {
      this.count({ malformed: 1 });
      return;
    }
    const meta = MESSAGE_META[envelope.type] as MessageMeta | undefined;
    if (meta === undefined) {
      this.count({ unknown: 1 });
      return;
    }
    switch (envelope.type) {
      case 'boot.ready':
        this.handleBootReady();
        break;
      case 'state.snapshot':
        this.handleSnapshot(envelope.payload);
        break;
      case 'command.result':
        this.handleCommandResult(envelope.payload);
        break;
      case 'error.report':
        this.handleErrorReport(envelope.payload);
        break;
      default:
        break;
    }
    this.dispatchLocal(envelope.type, envelope.payload);
  }

  private asEnvelope(raw: unknown): Envelope | null {
    const data = asRecord(raw);
    if (data === null || data['v'] !== PROTOCOL_VERSION) {
      return null;
    }
    const type = data['type'];
    if (typeof type !== 'string' || type.length === 0) {
      return null;
    }
    const payload = data['payload'];
    if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
      return null;
    }
    const id = data['id'];
    if (id !== undefined && typeof id !== 'string') {
      return null;
    }
    return id === undefined
      ? { v: PROTOCOL_VERSION, type: type as MessageType, payload }
      : { v: PROTOCOL_VERSION, type: type as MessageType, id, payload };
  }

  private dispatchLocal(type: string, payload: unknown): void {
    const set = this.handlers.get(type);
    if (set === undefined) {
      return;
    }
    for (const handler of [...set]) {
      handler(payload);
    }
  }

  private handleBootReady(): void {
    if (this.isReady()) {
      return;
    }
    this.store.set({
      status: 'ready',
      progress: 1,
      link: 'ready',
      stale: false,
      fatal: null,
      loadingTimedOut: false,
    });
    this.emit('state.query', {});
    this.flushExpectations();
  }

  private handleSnapshot(payload: unknown): void {
    const snapshot = asStateSnapshot(payload);
    if (snapshot === null) {
      this.count({ malformed: 1 });
      return;
    }
    this.store.set({
      snapshot,
      paused: snapshot.paused,
      timeScale: snapshot.timeScale,
      bridge: snapshot.bridge,
      link: 'ready',
      stale: false,
    });
  }

  private handleCommandResult(payload: unknown): void {
    const data = asRecord(payload);
    const id = typeof data?.['id'] === 'string' ? data['id'] : '';
    if (id === '') {
      this.count({ malformed: 1 });
      return;
    }
    const pending = this.pending.get(id);
    if (pending === undefined) {
      this.count({ dropped: 1 });
      return;
    }
    this.pending.delete(id);
    globalThis.clearTimeout(pending.timer);
    pending.resolve({
      id,
      ok: data?.['ok'] === true,
      code: typeof data?.['code'] === 'string' ? data['code'] : '',
      message: typeof data?.['message'] === 'string' ? data['message'] : '',
    });
  }

  private handleErrorReport(payload: unknown): void {
    const data = asRecord(payload);
    if (data === null || data['severity'] !== 'fatal') {
      return;
    }
    const code = typeof data['code'] === 'string' ? data['code'] : '';
    const title = typeof data['message'] === 'string' ? data['message'] : '引擎上报致命错误';
    this.store.set({
      status: 'fatal',
      fatal: { code, title, bullets: ['引擎上报 error.report(severity=fatal)', '请查看引擎日志后重载页面'] },
    });
  }

  private count(delta: Partial<BridgeStats>): void {
    const current = this.store.get().bridge;
    this.store.set({
      bridge: {
        sent: current.sent + (delta.sent ?? 0),
        dropped: current.dropped + (delta.dropped ?? 0),
        malformed: current.malformed + (delta.malformed ?? 0),
        unknown: current.unknown + (delta.unknown ?? 0),
        unattached: current.unattached + (delta.unattached ?? 0),
      },
    });
  }

  private warnHostMissingOnce(): void {
    if (this.warnedHostMissing) {
      return;
    }
    this.warnedHostMissing = true;
    console.warn('[M10] 页面宿主 window.__roboBridge 不存在：消息丢弃（M11 §5 pageHostMissing）');
  }
}

/** 创建会话；宿主在 `start` / `attachInstance` 时解析。 */
export function createUnitySession(options: UnitySessionOptions): UnitySession {
  return new UnitySessionImpl(options);
}
