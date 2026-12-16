import * as net from 'net';
import { reconnectDelay } from './protocol';

export interface ListenerHandlers {
  /** The lines to send right after connecting, which introduce this window to the helper. */
  hello(): string[];
  /** One trimmed line from the helper. */
  line(text: string): void;
}

/** The window's long-lived connection to the helper's pipe, reconnecting until stopped. */
export class PipeListener {
  private socket: net.Socket | undefined;
  private timer: NodeJS.Timeout | undefined;
  private delay = 125;
  private stopped = false;

  constructor(
    private readonly pipe: string,
    private readonly handlers: ListenerHandlers,
  ) {}

  start(): void {
    if (this.stopped) {
      return;
    }
    const socket = net.connect(this.pipe);
    const openedAt = Date.now();
    const received = { partial: '' };
    this.socket = socket;
    socket.setEncoding('utf8');
    socket.on('connect', () => {
      socket.write(this.handlers.hello().map((line) => `${line}\n`).join(''));
    });
    socket.on('data', (chunk: string) => {
      const lines = (received.partial + chunk).split('\n');
      received.partial = lines.pop() ?? '';
      for (const line of lines) {
        this.handlers.line(line.trim());
      }
    });
    socket.on('error', () => {
      // A failed or dropped connection also emits 'close', which reconnects.
    });
    socket.on('close', () => {
      if (this.stopped) {
        return;
      }
      this.delay = reconnectDelay(this.delay, Date.now() - openedAt);
      this.timer = setTimeout(() => {
        this.timer = undefined;
        this.start();
      }, this.delay);
    });
  }

  /** Connects without waiting out the current delay, for when a helper has just been started. */
  reconnectNow(): void {
    this.delay = 125;
    if (this.timer && !this.stopped) {
      clearTimeout(this.timer);
      this.timer = undefined;
      this.start();
    }
  }

  get connected(): boolean {
    return this.socket !== undefined && !this.socket.connecting && !this.socket.destroyed;
  }

  /** Sends lines when connected; while disconnected they are dropped, since the next hello carries the current state. */
  send(...lines: string[]): void {
    const { socket } = this;
    if (socket && !socket.connecting && !socket.destroyed) {
      socket.write(lines.map((line) => `${line}\n`).join(''));
    }
  }

  stop(): void {
    this.stopped = true;
    clearTimeout(this.timer);
    this.socket?.destroy();
  }
}
