import * as fs from 'fs';
import * as path from 'path';
import * as vscode from 'vscode';
import { isRecord } from '../util/guards';
import { parseJsonc } from '../util/jsonc';
import { isHighContrast, type ThemeKind } from './kind';

const preferredSetting: Record<ThemeKind, string> = {
  1: 'preferredLightColorTheme',
  2: 'preferredDarkColorTheme',
  3: 'preferredHighContrastColorTheme',
  4: 'preferredHighContrastLightColorTheme',
};

/** The name of the theme VS Code shows, following the automatic light, dark and high-contrast switches. */
export function activeThemeName(kind: ThemeKind): string | undefined {
  const workbench = vscode.workspace.getConfiguration('workbench');
  const window = vscode.workspace.getConfiguration('window');
  if ((isHighContrast(kind) && window.get('autoDetectHighContrast')) || window.get('autoDetectColorScheme')) {
    return workbench.get<string>(preferredSetting[kind]);
  }
  return workbench.get<string>('colorTheme');
}

/** The themes an extension contributes, read defensively since its package.json is untyped. */
function contributedThemes(packageJson: unknown): Record<string, unknown>[] {
  const contributes = isRecord(packageJson) ? packageJson.contributes : undefined;
  const themes = isRecord(contributes) ? contributes.themes : undefined;
  return Array.isArray(themes) ? themes.filter(isRecord) : [];
}

/** The file of the installed extension theme with this name. */
export function themeFile(name: string): string | undefined {
  for (const extension of vscode.extensions.all) {
    for (const theme of contributedThemes(extension.packageJSON)) {
      if ((theme.id ?? theme.label) === name && typeof theme.path === 'string') {
        return path.join(extension.extensionPath, theme.path);
      }
    }
  }
  return undefined;
}

/** A theme file's colours, with the colours of the files it includes underneath. */
export function themeColors(file: string, depth = 0): Record<string, unknown> {
  const theme = parseJsonc(fs.readFileSync(file, 'utf8'));
  if (!isRecord(theme)) {
    return {};
  }
  const include =
    typeof theme.include === 'string' && theme.include.endsWith('.json') && depth < 8
      ? themeColors(path.join(path.dirname(file), theme.include), depth + 1)
      : {};
  return { ...include, ...(isRecord(theme.colors) ? theme.colors : {}) };
}
