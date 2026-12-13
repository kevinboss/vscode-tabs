import * as vscode from 'vscode';
import { themeLine } from '../pipe/protocol';
import { chromeColors, customColors, type ChromeColors } from './colors';
import type { ThemeKind } from './kind';
import { layoutMetrics } from './metrics';
import { activeThemeName, themeColors, themeFile } from './source';

/** The settings whose change alters what the theme line reports. */
export const themeSettings = [
  'workbench.colorTheme',
  'workbench.preferredDarkColorTheme',
  'workbench.preferredLightColorTheme',
  'workbench.preferredHighContrastColorTheme',
  'workbench.preferredHighContrastLightColorTheme',
  'window.autoDetectColorScheme',
  'window.autoDetectHighContrast',
  'workbench.colorCustomizations',
  'workbench.hover.delay',
  'workbench.modernUIFrostedGlass',
  'workbench.modernUIFrostedGlassOpacity',
  'workbench.reduceTransparency',
  'workbench.experimental.modernUI',
  'workbench.sizeCustomizations',
  'window.density.layout',
  'window.commandCenter',
  'window.zoomLevel',
  'workbench.layoutControl.enabled',
  'workbench.layoutControl.type',
];

/** The theme line for the window's current settings and theme. */
export function currentThemeLine(): string {
  const workbench = vscode.workspace.getConfiguration('workbench');
  const window = vscode.workspace.getConfiguration('window');
  const kind = vscode.window.activeColorTheme.kind as ThemeKind;
  const metrics = layoutMetrics(
    {
      hoverDelay: workbench.get('hover.delay'),
      modernUI: workbench.get('experimental.modernUI'),
      frostedGlass: workbench.get('modernUIFrostedGlass'),
      frostedGlassOpacity: workbench.get('modernUIFrostedGlassOpacity'),
      reduceTransparency: workbench.get('reduceTransparency'),
      densityLayout: window.get('density.layout'),
      sizeCustomizations: workbench.get('sizeCustomizations'),
      commandCenter: window.get('commandCenter'),
    },
    kind,
  );
  return themeLine({ ...metrics, ...currentChromeColors(kind) });
}

/** The tab strip's colours for the active theme, or none when its file cannot be found or read. */
function currentChromeColors(kind: ThemeKind): Partial<ChromeColors> {
  try {
    const name = activeThemeName(kind);
    const file = name && themeFile(name);
    if (!name || !file) {
      return {};
    }
    const customizations = vscode.workspace.getConfiguration('workbench').get<Record<string, unknown>>('colorCustomizations') ?? {};
    return chromeColors({ ...themeColors(file), ...customColors(customizations, name) }, kind);
  } catch {
    return {};
  }
}
