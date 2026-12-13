import { spawn } from 'child_process';
import * as fs from 'fs';
import * as path from 'path';
import * as vscode from 'vscode';

/**
 * Starts the Windows helper that draws the tab strip, detached so it outlives this window.
 * Starting it from every window is safe: a mutex keeps one helper running, and a newer version takes over from an older one.
 */
export function startHelper(context: vscode.ExtensionContext): void {
  const configured = vscode.workspace.getConfiguration('vscodeTabs').get<string>('executable');
  const executable =
    configured !== undefined && configured.length > 0 ? configured : path.join(context.extensionPath, 'bin', 'vscode-tabs.exe');
  if (!fs.existsSync(executable)) {
    return;
  }
  const helper = spawn(executable, [], { detached: true, stdio: 'ignore', windowsHide: true });
  helper.on('error', (error) => {
    void vscode.window.showWarningMessage(`Window Tabs could not start its helper: ${error.message}`);
  });
  helper.unref();
}
