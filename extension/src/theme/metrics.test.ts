import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ThemeKind } from './kind';
import { layoutMetrics, type LayoutSettings } from './metrics';

const classic: LayoutSettings = {
  hoverDelay: 500,
  modernUI: false,
  frostedGlass: false,
  frostedGlassOpacity: undefined,
  reduceTransparency: 'off',
  densityLayout: 'default',
  sizeCustomizations: undefined,
  commandCenter: false,
};

test('the classic layout has no gap, no glass and the short title bar', () => {
  assert.deepEqual(layoutMetrics(classic, ThemeKind.Dark), { delay: 500, glass: 100, glassAuto: 0, gap: 0, titleBar: 30 });
});

test('the modern layout takes its panel spacing and frosted glass', () => {
  const modern = { ...classic, modernUI: true, frostedGlass: true, frostedGlassOpacity: 65, sizeCustomizations: { 'panels.spacing': 8 } };
  assert.deepEqual(layoutMetrics(modern, ThemeKind.Dark), { delay: 500, glass: 65, glassAuto: 0, gap: 8, titleBar: 30 });
});

test('out-of-range values fall back or are clamped', () => {
  const odd = {
    ...classic,
    hoverDelay: 'soon',
    modernUI: true,
    frostedGlass: true,
    frostedGlassOpacity: 20,
    sizeCustomizations: { 'panels.spacing': 99 },
    commandCenter: true,
  };
  assert.deepEqual(layoutMetrics(odd, ThemeKind.Dark), { delay: '', glass: 50, glassAuto: 0, gap: 4, titleBar: 35 });
});

test('high contrast, reduced transparency and the compact density switch the glass and gap off', () => {
  const modern = { ...classic, modernUI: true, frostedGlass: true, frostedGlassOpacity: 70 };
  assert.equal(layoutMetrics(modern, ThemeKind.HighContrast).glass, 100);
  assert.equal(layoutMetrics({ ...modern, reduceTransparency: 'on' }, ThemeKind.Dark).glass, 100);
  assert.equal(layoutMetrics({ ...modern, reduceTransparency: 'auto' }, ThemeKind.Dark).glassAuto, 1);
  assert.equal(layoutMetrics({ ...modern, densityLayout: 'compact' }, ThemeKind.Dark).gap, 0);
});
