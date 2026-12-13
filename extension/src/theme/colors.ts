import { opaque, withAlpha } from '../util/color';
import { isRecord } from '../util/guards';
import { isHighContrast, ThemeKind } from './kind';

const { Light, Dark, HighContrast, HighContrastLight } = ThemeKind;

type PerKind = Partial<Record<ThemeKind, string>>;

/** VS Code's built-in defaults for the keys a theme may leave out. */
const defaultColors: Record<string, PerKind> = {
  'list.hoverBackground': { [Light]: '#f0f0f0', [Dark]: '#2a2d2e', [HighContrast]: '#ffffff1a', [HighContrastLight]: '#0f4a851a' },
  'list.inactiveSelectionBackground': { [Light]: '#e4e6f1', [Dark]: '#37373d', [HighContrastLight]: '#0f4a851a' },
  'icon.foreground': { [Light]: '#424242', [Dark]: '#c5c5c5', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  'toolbar.hoverBackground': { [Light]: '#b8b8b850', [Dark]: '#5a5d5e50' },
  'titleBar.activeBackground': { [Light]: '#dddddd', [Dark]: '#3c3c3c', [HighContrast]: '#000000', [HighContrastLight]: '#ffffff' },
  'panelTitle.activeForeground': { [Light]: '#424242', [Dark]: '#e7e7e7', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  focusBorder: { [Light]: '#0090f1', [Dark]: '#007fd4', [HighContrast]: '#f38518', [HighContrastLight]: '#006bbd' },
  'editorWidget.background': { [Light]: '#f3f3f3', [Dark]: '#252526', [HighContrast]: '#0c141f', [HighContrastLight]: '#ffffff' },
  foreground: { [Light]: '#616161', [Dark]: '#cccccc', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  contrastBorder: { [HighContrast]: '#6fc3df', [HighContrastLight]: '#0f4a85' },
};

const shellBase: Record<ThemeKind, string> = {
  [Light]: '#f3f3f3',
  [Dark]: '#252526',
  [HighContrast]: '#000000',
  [HighContrastLight]: '#ffffff',
};

export type ChromeColors = Record<
  | 'bar'
  | 'tabActive'
  | 'tabActiveBorder'
  | 'tabActiveText'
  | 'tabInactiveText'
  | 'tabHover'
  | 'tabHoverText'
  | 'icon'
  | 'iconHover'
  | 'card'
  | 'cardBorder'
  | 'cardText',
  string
>;

/** The colours the helper paints its tab strip with, from a theme's colours and its kind's defaults. */
export function chromeColors(colors: Record<string, unknown>, kind: ThemeKind): ChromeColors {
  const own = (key: string): string | undefined => (typeof colors[key] === 'string' ? colors[key] : undefined);
  const color = (...keys: string[]): string => {
    for (const key of keys) {
      const value = own(key) ?? defaultColors[key]?.[kind];
      if (value) {
        return value;
      }
    }
    return '';
  };
  const highContrast = isHighContrast(kind);
  const widgetText = color('editorWidget.foreground', 'foreground');
  const widgetBorder = own('editorWidget.border') ?? (highContrast ? color('contrastBorder') : withAlpha(widgetText, 0.2));
  const panelText = color('panelTitle.activeForeground');
  const tabInactiveText =
    own('panelTitle.inactiveForeground') ?? (highContrast ? panelText : withAlpha(panelText, kind === Light ? 0.75 : 0.6));
  return {
    bar: opaque(color('titleBar.activeBackground'), shellBase[kind]),
    tabActive: color('modernTab.activeBackground', 'list.inactiveSelectionBackground'),
    tabActiveBorder: highContrast ? color('contrastActiveBorder', 'focusBorder') : '',
    tabActiveText: color('modernTab.activeForeground', 'list.inactiveSelectionForeground', 'foreground'),
    tabInactiveText,
    tabHover: color('modernTab.hoverBackground', 'list.hoverBackground'),
    tabHoverText: color('modernTab.hoverForeground', 'list.hoverForeground', 'foreground'),
    icon: color('icon.foreground'),
    iconHover: color('toolbar.hoverBackground'),
    card: color('editorHoverWidget.background', 'editorWidget.background'),
    cardBorder: own('editorHoverWidget.border') ?? widgetBorder,
    cardText: color('editorHoverWidget.foreground', 'editorWidget.foreground', 'foreground'),
  };
}

/** Whether a scoped `colorCustomizations` key such as `[Default Dark*][Monokai]` applies to the named theme. */
export function scopeMatches(key: string, name: string): boolean {
  return [...key.matchAll(/\[([^\]]+)\]/g)].some(([, pattern]) => {
    if (pattern === undefined) {
      return false;
    }
    const expression = pattern.replace(/[.+?^${}()|\\]/g, '\\$&').replace(/\*/g, '.*');
    return new RegExp(`^${expression}$`).test(name);
  });
}

/** The user's `workbench.colorCustomizations` that apply to the named theme, scoped ones over unscoped ones. */
export function customColors(customizations: Record<string, unknown>, name: string): Record<string, unknown> {
  const unscoped = Object.fromEntries(Object.entries(customizations).filter(([key]) => !key.startsWith('[')));
  return Object.entries(customizations)
    .flatMap(([key, value]) => (key.startsWith('[') && isRecord(value) && scopeMatches(key, name) ? [value] : []))
    .reduce<Record<string, unknown>>((merged, scoped) => ({ ...merged, ...scoped }), unscoped);
}
