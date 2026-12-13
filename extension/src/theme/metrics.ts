import { isRecord } from '../util/guards';
import { isHighContrast, type ThemeKind } from './kind';

export interface LayoutSettings {
  hoverDelay: unknown;
  modernUI: unknown;
  frostedGlass: unknown;
  frostedGlassOpacity: unknown;
  reduceTransparency: unknown;
  densityLayout: unknown;
  sizeCustomizations: unknown;
  commandCenter: unknown;
}

export interface LayoutMetrics {
  delay: number | '';
  glass: number;
  glassAuto: 0 | 1;
  gap: number;
  titleBar: number;
}

/** The layout values the helper mirrors, from the workbench and window settings that shape VS Code's own tabs. */
export function layoutMetrics(settings: LayoutSettings, kind: ThemeKind): LayoutMetrics {
  return {
    delay: typeof settings.hoverDelay === 'number' && Number.isFinite(settings.hoverDelay) ? Math.round(settings.hoverDelay) : '',
    glass: glassOpacity(settings, kind),
    glassAuto: settings.reduceTransparency === 'auto' ? 1 : 0,
    gap: panelSpacing(settings),
    titleBar: settings.commandCenter === true ? 35 : 30,
  };
}

function panelSpacing(settings: LayoutSettings): number {
  if (settings.modernUI !== true || settings.densityLayout === 'compact') {
    return 0;
  }
  const spacing = isRecord(settings.sizeCustomizations) ? settings.sizeCustomizations['panels.spacing'] : undefined;
  return typeof spacing === 'number' && Number.isInteger(spacing) && spacing >= 0 && spacing <= 16 ? spacing : 4;
}

function glassOpacity(settings: LayoutSettings, kind: ThemeKind): number {
  const enabled =
    settings.modernUI === true &&
    settings.frostedGlass === true &&
    settings.reduceTransparency !== 'on' &&
    settings.reduceTransparency !== true &&
    !isHighContrast(kind);
  const opacity = settings.frostedGlassOpacity;
  return enabled ? Math.min(100, Math.max(50, typeof opacity === 'number' && Number.isFinite(opacity) ? opacity : 80)) : 100;
}
