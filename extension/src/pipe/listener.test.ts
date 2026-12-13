import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as net from 'node:net';
import * as os from 'node:os';
import * as path from 'node:path';
import { test } from 'node:test';
import { PipeListener } from './listener';
import { sendCommand } from './send';

/** A fresh pipe for one test: a named pipe on Windows, a socket file elsewhere. */
function socketPath(): string {
  if (process.platform === 'win32') {
    return `\\\\.\\pipe\\vscode-tabs-test-${process.pid}-${Math.random().toString(36).slice(2)}`;
  }
  return path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'vscode-tabs-')), 'pipe');
}

function serve(pipe: string, onConnection: (socket: net.Socket) => void): Promise<net.Server> {
  return new Promise((resolve) => {
    const server = net.createServer(onConnection);
    server.listen(pipe, () => resolve(server));
  });
}

function readLines(socket: net.Socket, count: number): Promise<string[]> {
  return new Promise((resolve) => {
    let buffer = '';
    socket.setEncoding('utf8');
    socket.on('data', (chunk: string) => {
      buffer += chunk;
      const lines = buffer.split('\n').filter(Boolean);
      if (lines.length >= count) {
        resolve(lines.slice(0, count));
      }
    });
  });
}

test('the listener says hello, passes on trimmed lines and sends while connected', async () => {
  const pipe = socketPath();
  let helperReceived!: Promise<string[]>;
  const server = await serve(pipe, (socket) => {
    helperReceived = readLines(socket, 3);
    socket.write('go 1\r\nnew-wi');
    socket.write('ndow-any 2\n');
  });
  const received: string[] = [];
  let listener!: PipeListener;
  await new Promise<void>((resolve) => {
    listener = new PipeListener(pipe, {
      hello: () => ['listen', 'prompt 0'],
      line: (text) => {
        received.push(text);
        if (received.length === 2) {
          listener.send('claim 2');
          resolve();
        }
      },
    });
    listener.start();
  });
  assert.deepEqual(received, ['go 1', 'new-window-any 2']);
  assert.deepEqual(await helperReceived, ['listen', 'prompt 0', 'claim 2']);
  listener.stop();
  server.close();
});

test('the listener reconnects after the helper drops it', async () => {
  const pipe = socketPath();
  const server = await serve(pipe, (socket) => socket.destroy());
  let hellos = 0;
  await new Promise<void>((resolve) => {
    const listener = new PipeListener(pipe, {
      hello: () => {
        hellos++;
        if (hellos === 2) {
          listener.stop();
          resolve();
        }
        return ['listen'];
      },
      line: () => {},
    });
    listener.start();
  });
  assert.equal(hellos, 2);
  server.close();
});

test('sendCommand delivers one line without the fallback', async () => {
  const pipe = socketPath();
  let delivered!: Promise<string[]>;
  const server = await serve(pipe, (socket) => {
    delivered = readLines(socket, 1);
  });
  let fallbacks = 0;
  sendCommand(pipe, 'next', () => fallbacks++);
  await new Promise((resolve) => setTimeout(resolve, 100));
  assert.deepEqual(await delivered, ['next']);
  assert.equal(fallbacks, 0);
  server.close();
});

test('sendCommand runs the fallback when nobody listens', async () => {
  await new Promise<void>((resolve) => sendCommand(socketPath(), 'next', resolve));
});
