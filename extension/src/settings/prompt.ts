import * as vscode from 'vscode';
import { requiredSettings } from './required';

const declinedKey = 'settingsPromptDeclined';

/** Offers to apply the required settings that are missing, unless the user asked not to be asked again. */
export async function promptForSettings(context: vscode.ExtensionContext): Promise<void> {
  if (context.globalState.get(declinedKey)) {
    return;
  }
  const missing = requiredSettings.filter(
    (setting) => !setting.accepts(vscode.workspace.getConfiguration(setting.section).get(setting.name)),
  );
  if (missing.length === 0) {
    return;
  }
  const names = missing.map((setting) => `${setting.section}.${setting.name}`).join(', ');
  const choice = await vscode.window.showInformationMessage(
    `Window Tabs needs these settings changed: ${names}.`,
    'Apply',
    "Don't Ask Again",
  );
  if (choice === 'Apply') {
    for (const setting of missing) {
      const config = vscode.workspace.getConfiguration(setting.section);
      await config.update(setting.name, setting.fix(config.inspect(setting.name)?.globalValue), vscode.ConfigurationTarget.Global);
    }
  } else if (choice === "Don't Ask Again") {
    await context.globalState.update(declinedKey, true);
  }
}
