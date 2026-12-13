import * as net from 'net';

/** Sends one command over a short-lived connection; `unavailable` runs when the helper is not listening. */
export function sendCommand(pipe: string, command: string, unavailable?: () => void): void {
  let connected = false;
  const socket = net.connect(pipe);
  socket.on('connect', () => {
    connected = true;
  });
  socket.on('error', () => {
    if (!connected) {
      unavailable?.();
    }
  });
  socket.end(`${command}\n`);
}
