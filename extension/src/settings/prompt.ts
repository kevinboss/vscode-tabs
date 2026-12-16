import * as vscode from 'vscode';
import { applySettings, missingSettingNames } from './apply';

const declinedKey = 'settingsPromptDeclined';

/** Offers to apply the required settings that are missing, unless the user asked not to be asked again. */
export async function promptForSettings(context: vscode.ExtensionContext): Promise<void> {
  if (context.globalState.get(declinedKey)) {
    return;
  }
  const missing = missingSettingNames();
  if (missing.length === 0) {
    return;
  }
  const choice = await vscode.window.showInformationMessage(
    `Show your VS Code windows as tabs? This changes your user settings: ${missing.join(', ')}.`,
    'Apply',
    "Don't Ask Again",
  );
  if (choice === 'Apply') {
    await applySettings();
  } else if (choice === "Don't Ask Again") {
    await context.globalState.update(declinedKey, true);
  }
}

/** The command behind "Apply Settings", for anyone who dismissed the prompt. */
export async function applySettingsCommand(): Promise<void> {
  if (missingSettingNames().length === 0) {
    void vscode.window.showInformationMessage('Window Tabs already has the settings it needs.');
    return;
  }
  await applySettings();
}
