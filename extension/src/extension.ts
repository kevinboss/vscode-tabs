import * as os from 'os';
import * as vscode from 'vscode';
import { startHelper } from './helper';
import { PipeListener } from './pipe/listener';
import { claimLine, parseRequest, pipeName, promptLine } from './pipe/protocol';
import { sendCommand } from './pipe/send';
import { promptForSettings } from './settings/prompt';
import { currentThemeLine, themeSettings } from './theme/current';
import { currentFolderLine, currentTitleLine, ownsWindow, willPrompt } from './window/state';

export function activate(context: vscode.ExtensionContext): void {
  if (process.platform !== 'win32') {
    return;
  }
  const pipe = pipeName(os.userInfo().username);
  const reported = { prompt: false };

  const listener: PipeListener = new PipeListener(pipe, {
    hello: () => {
      reported.prompt = willPrompt();
      return ['listen', currentFolderLine(), currentTitleLine(), currentThemeLine(), promptLine(reported.prompt)];
    },
    line: (text) => {
      const request = parseRequest(text);
      if (request?.kind === 'go') {
        void vscode.commands.executeCommand('workbench.action.newWindow');
      } else if (request?.kind === 'new-window-any' || (request?.kind === 'new-window' && ownsWindow(request.folder))) {
        listener.send(claimLine(request.id));
      }
    },
  });

  const send = (command: string, fallback?: string): void => {
    sendCommand(
      pipe,
      command,
      fallback
        ? () => {
            void vscode.commands.executeCommand(fallback);
          }
        : undefined,
    );
  };

  const reportTheme = (): void => {
    listener.send(currentFolderLine(), currentThemeLine());
    send('theme');
  };

  const reportPrompt = (): void => {
    const now = willPrompt();
    if (now === reported.prompt || !listener.connected) {
      return;
    }
    reported.prompt = now;
    listener.send(promptLine(now));
  };

  context.subscriptions.push(
    { dispose: () => { listener.stop(); } },
    vscode.commands.registerCommand('vscodeTabs.nextTab', () => {
      send('next', 'workbench.action.quickOpenPreviousRecentlyUsedEditorInGroup');
    }),
    vscode.commands.registerCommand('vscodeTabs.previousTab', () => {
      send('previous', 'workbench.action.quickOpenLeastRecentlyUsedEditorInGroup');
    }),
    vscode.window.onDidChangeActiveColorTheme(reportTheme),
    vscode.workspace.onDidChangeWorkspaceFolders(reportTheme),
    vscode.workspace.onDidChangeTextDocument(reportPrompt),
    vscode.workspace.onDidSaveTextDocument(reportPrompt),
    vscode.workspace.onDidCloseTextDocument(reportPrompt),
    vscode.workspace.onDidChangeNotebookDocument(reportPrompt),
    vscode.workspace.onDidSaveNotebookDocument(reportPrompt),
    vscode.workspace.onDidCloseNotebookDocument(reportPrompt),
    vscode.workspace.onDidChangeConfiguration((event) => {
      if (themeSettings.some((section) => event.affectsConfiguration(section))) {
        reportTheme();
      }
      if (event.affectsConfiguration('window.dialogStyle') || event.affectsConfiguration('files.hotExit')) {
        reportPrompt();
      }
      if (event.affectsConfiguration('window.titleSeparator')) {
        listener.send(currentTitleLine());
      }
    }),
  );
  void promptForSettings(context);
  listener.start();
  startHelper(context);
}
