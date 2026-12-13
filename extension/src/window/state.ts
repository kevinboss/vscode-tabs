import * as vscode from 'vscode';
import { folderLine, titleLine } from '../pipe/protocol';

/** The window's folder line: its workspace file or first folder on disk, empty for anything else. */
export function currentFolderLine(): string {
  const uri = vscode.workspace.workspaceFile ?? vscode.workspace.workspaceFolders?.[0]?.uri;
  return folderLine(uri?.scheme === 'file' ? uri.fsPath : '');
}

/** The window's title line: the app name and the separator its title uses. */
export function currentTitleLine(): string {
  const separator = vscode.workspace.getConfiguration('window').get('titleSeparator');
  return titleLine(vscode.env.appName, typeof separator === 'string' && separator ? separator : ' - ');
}

/** Whether closing the window would stop on VS Code's own save prompt. */
export function willPrompt(): boolean {
  const custom = vscode.workspace.getConfiguration('window').get('dialogStyle') === 'custom';
  const hotExitOff = vscode.workspace.getConfiguration('files').get('hotExit') === 'off';
  const dirty =
    vscode.workspace.textDocuments.some((document) => document.isDirty) ||
    vscode.workspace.notebookDocuments.some((notebook) => notebook.isDirty);
  return custom && hotExitOff && dirty;
}

const normalize = (value: string): string => value.replace(/[\\/]+$/, '').toLowerCase();

/** Whether a new-window request for this folder belongs to this window; without a folder, the focused window takes it. */
export function ownsWindow(folder: string): boolean {
  if (!folder) {
    return vscode.window.state.focused;
  }
  return [vscode.workspace.workspaceFolders?.[0]?.uri, vscode.workspace.workspaceFile]
    .filter((uri): uri is vscode.Uri => uri?.scheme === 'file')
    .some((uri) => normalize(uri.fsPath) === normalize(folder));
}
