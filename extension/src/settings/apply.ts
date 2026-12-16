import * as vscode from 'vscode';
import { missingSettings, requiredSettings, settingWrites, type ReadSetting } from './required';

/** The value in the user settings, so that a workspace's own value does not decide for the whole installation. */
const userValue: ReadSetting = (setting) => {
  const values = vscode.workspace.getConfiguration(setting.section).inspect(setting.name);
  return values?.globalValue ?? values?.defaultValue;
};

const fullName = (setting: { section: string; name: string }): string => `${setting.section}.${setting.name}`;

export const missingSettingNames = (): string[] => missingSettings(userValue).map(fullName);

export const settingsReady = (): boolean => missingSettings(userValue).length === 0;

export const affectsSettings = (event: vscode.ConfigurationChangeEvent): boolean =>
  requiredSettings.some((setting) => event.affectsConfiguration(fullName(setting)));

export async function applySettings(): Promise<void> {
  for (const { section, name, value, waitMs } of settingWrites(userValue)) {
    await vscode.workspace.getConfiguration(section).update(name, value, vscode.ConfigurationTarget.Global);
    if (waitMs !== undefined) {
      await new Promise((resolve) => setTimeout(resolve, waitMs));
    }
  }
}
