import * as net from 'net';

/** Sends one command over a short-lived connection; `unavailable` runs when the helper is not listening. */
export function sendCommand(pipe: string, command: string, unavailable?: () => void): void {
  const socket = net.connect(pipe);
  const failed = (): void => unavailable?.();
  socket.on('error', failed);
  socket.once('connect', () => {
    socket.off('error', failed);
    socket.on('error', () => {
      // Once connected, the command is on its way; a late error changes nothing.
    });
  });
  socket.end(`${command}\n`);
}
