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
    return `\\\\.\\pipe\\vscode-tabs-test-${String(process.pid)}-${Math.random().toString(36).slice(2)}`;
  }
  return path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'vscode-tabs-')), 'pipe');
}

function serve(pipe: string, onConnection: (socket: net.Socket) => void): Promise<net.Server> {
  return new Promise((resolve) => {
    const server = net.createServer(onConnection);
    server.listen(pipe, () => {
      resolve(server);
    });
  });
}

/** The first `count` lines the helper side receives on a connection. */
function readLines(socket: net.Socket, count: number): Promise<string[]> {
  return new Promise((resolve) => {
    const received = { text: '' };
    socket.setEncoding('utf8');
    socket.on('data', (chunk: string) => {
      received.text += chunk;
      const lines = received.text.split('\n').filter(Boolean);
      if (lines.length >= count) {
        resolve(lines.slice(0, count));
      }
    });
  });
}

/** Resolves with the lines read on the server's first connection, after `greet` has written to it. */
function firstConnection(pipe: string, count: number, greet: (socket: net.Socket) => void) {
  const lines = Promise.withResolvers<string[]>();
  const server = serve(pipe, (socket) => {
    readLines(socket, count).then(lines.resolve, lines.reject);
    greet(socket);
  });
  return { server, lines: lines.promise };
}

test('the listener says hello, passes on trimmed lines and sends while connected', async () => {
  const pipe = socketPath();
  const helper = firstConnection(pipe, 3, (socket) => {
    socket.write('go 1\r\nnew-wi');
    socket.write('ndow-any 2\n');
  });
  const server = await helper.server;
  const received: string[] = [];
  const twoLines = Promise.withResolvers<undefined>();
  const listener: PipeListener = new PipeListener(pipe, {
    hello: () => ['listen', 'prompt 0'],
    line: (text) => {
      received.push(text);
      if (received.length === 2) {
        listener.send('claim 2');
        twoLines.resolve(undefined);
      }
    },
  });
  listener.start();
  await twoLines.promise;
  assert.deepEqual(received, ['go 1', 'new-window-any 2']);
  assert.deepEqual(await helper.lines, ['listen', 'prompt 0', 'claim 2']);
  listener.stop();
  server.close();
});

test('the listener reconnects after the helper drops it', async () => {
  const pipe = socketPath();
  const server = await serve(pipe, (socket) => socket.destroy());
  const hellos: string[] = [];
  const second = Promise.withResolvers<undefined>();
  const listener: PipeListener = new PipeListener(pipe, {
    hello: () => {
      hellos.push('listen');
      if (hellos.length === 2) {
        listener.stop();
        second.resolve(undefined);
      }
      return ['listen'];
    },
    line: () => undefined,
  });
  listener.start();
  await second.promise;
  assert.equal(hellos.length, 2);
  server.close();
});

test('reconnectNow connects without waiting out the delay', async () => {
  const pipe = socketPath();
  const hello = Promise.withResolvers<undefined>();
  const listener: PipeListener = new PipeListener(pipe, {
    hello: () => {
      hello.resolve(undefined);
      return ['listen'];
    },
    line: () => undefined,
  });
  listener.start();
  await new Promise((resolve) => setTimeout(resolve, 2200));
  const server = await serve(pipe, () => undefined);
  const asked = Date.now();
  listener.reconnectNow();
  await hello.promise;
  assert.ok(Date.now() - asked < 500);
  listener.stop();
  server.close();
});

test('sendCommand delivers one line without the fallback', async () => {
  const pipe = socketPath();
  const helper = firstConnection(pipe, 1, () => undefined);
  const server = await helper.server;
  const fallbacks: string[] = [];
  sendCommand(pipe, 'next', () => fallbacks.push('next'));
  assert.deepEqual(await helper.lines, ['next']);
  await new Promise((resolve) => setTimeout(resolve, 50));
  assert.deepEqual(fallbacks, []);
  server.close();
});

test('sendCommand runs the fallback when nobody listens', async () => {
  const fallback = Promise.withResolvers<undefined>();
  sendCommand(socketPath(), 'next', () => {
    fallback.resolve(undefined);
  });
  await fallback.promise;
});
