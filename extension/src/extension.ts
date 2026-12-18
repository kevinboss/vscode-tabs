import * as os from 'os';
import * as vscode from 'vscode';
import { startHelper } from './helper';
import { PipeListener } from './pipe/listener';
import { claimLine, parseRequest, pipeName, promptLine, readyLine } from './pipe/protocol';
import { deliverCommand, sendCommand } from './pipe/send';
import { affectsSettings, settingsReady } from './settings/apply';
import { applySettingsCommand, promptForSettings } from './settings/prompt';
import { currentThemeLine, themeSettings } from './theme/current';
import { uninstalledOnDisk } from './window/removal';
import { currentFolderLine, currentTitleLine, ownsWindow, willPrompt } from './window/state';

const removal: { report?: () => Promise<void> } = {};

export function activate(context: vscode.ExtensionContext): void {
  if (process.platform !== 'win32') {
    return;
  }
  const pipe = pipeName(os.userInfo().username);
  // Deactivation alone cannot tell an uninstall from a reload. An uninstall restarts the extension host, where the extension is still listed, but VS Code has already marked its folder as removed.
  removal.report = async (): Promise<void> => {
    if (
      vscode.extensions.getExtension(context.extension.id) === undefined ||
      uninstalledOnDisk(context.extensionPath, context.extension.id)
    ) {
      await deliverCommand(pipe, 'uninstalled');
    }
  };
  const reported = { prompt: false, ready: settingsReady() };

  const listener: PipeListener = new PipeListener(pipe, {
    hello: () => {
      reported.prompt = willPrompt();
      if (!reported.ready) {
        // An older helper ignores the ready line and would keep its tabs, so the bundled one takes over from it.
        startHelper(context);
      }
      return [
        'listen',
        currentFolderLine(),
        currentTitleLine(),
        currentThemeLine(),
        promptLine(reported.prompt),
        readyLine(reported.ready),
      ];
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

  const switchTab = (command: string, editorSwitcher: string): void => {
    const switchEditor = (): void => {
      void vscode.commands.executeCommand(editorSwitcher);
    };
    if (reported.ready) {
      sendCommand(pipe, command, switchEditor);
    } else {
      switchEditor();
    }
  };

  const reportTheme = (): void => {
    listener.send(currentFolderLine(), currentThemeLine());
    sendCommand(pipe, 'theme');
  };

  const reportPrompt = (): void => {
    const now = willPrompt();
    if (now === reported.prompt || !listener.connected) {
      return;
    }
    reported.prompt = now;
    listener.send(promptLine(now));
  };

  const reportReady = (): void => {
    const now = settingsReady();
    if (now === reported.ready) {
      return;
    }
    reported.ready = now;
    listener.send(readyLine(now));
    if (now) {
      startHelper(context);
      listener.reconnectNow();
    }
  };

  context.subscriptions.push(
    { dispose: () => { listener.stop(); } },
    vscode.extensions.onDidChange(() => {
      void removal.report?.();
    }),
    vscode.commands.registerCommand('vscodeTabs.nextTab', () => {
      switchTab('next', 'workbench.action.quickOpenPreviousRecentlyUsedEditorInGroup');
    }),
    vscode.commands.registerCommand('vscodeTabs.previousTab', () => {
      switchTab('previous', 'workbench.action.quickOpenLeastRecentlyUsedEditorInGroup');
    }),
    vscode.commands.registerCommand('vscodeTabs.applySettings', applySettingsCommand),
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
      if (affectsSettings(event)) {
        reportReady();
      }
      if (event.affectsConfiguration('window.titleSeparator')) {
        listener.send(currentTitleLine());
      }
    }),
  );
  void promptForSettings(context);
  listener.start();
  if (reported.ready) {
    startHelper(context);
  }
}

export function deactivate(): Promise<void> | undefined {
  return removal.report?.();
}
