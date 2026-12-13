/** The per-user named pipe the helper serves; both sides derive the name from the user name. */
export function pipeName(username: string): string {
  return `\\\\.\\pipe\\vscode-tabs-${username}`;
}

export type Request =
  | { kind: 'go' }
  | { kind: 'new-window-any'; id: string }
  | { kind: 'new-window'; id: string; folder: string };

/** Parses one line the helper sends to a listening window, or undefined for a line this side ignores. */
export function parseRequest(line: string): Request | undefined {
  if (/^go \d+$/.test(line)) {
    return { kind: 'go' };
  }
  const any = /^new-window-any (\d+)$/.exec(line);
  if (any) {
    return { kind: 'new-window-any', id: any[1]! };
  }
  const window = /^new-window (\d+) ?(.*)$/.exec(line);
  return window ? { kind: 'new-window', id: window[1]!, folder: window[2]! } : undefined;
}

export const claimLine = (id: string): string => `claim ${id}`;

export const folderLine = (folder: string): string => `folder ${folder}`;

export const titleLine = (appName: string, separator: string): string => `title ${appName}\t${separator}`;

export const promptLine = (prompt: boolean): string => `prompt ${prompt ? 1 : 0}`;

export function themeLine(fields: Record<string, string | number>): string {
  return `theme ${Object.entries(fields).map(([key, value]) => `${key}=${value}`).join(' ')}`;
}

/**
 * The wait before reconnecting: a connection that held for ten seconds starts over at 125 ms,
 * a quick drop doubles the last wait up to 30 s.
 */
export function reconnectDelay(previous: number, connectedForMs: number): number {
  return connectedForMs > 10000 ? 125 : Math.min(previous * 2, 30000);
}
