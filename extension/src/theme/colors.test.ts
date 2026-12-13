import assert from 'node:assert/strict';
import { test } from 'node:test';
import { chromeColors, customColors, scopeMatches } from './colors';
import { ThemeKind } from './kind';

test('chromeColors falls back to the defaults of the theme kind', () => {
  const colors = chromeColors({}, ThemeKind.Dark);
  assert.equal(colors.bar, '#3c3c3c');
  assert.equal(colors.tabActive, '#37373d');
  assert.equal(colors.tabActiveBorder, '');
  assert.equal(colors.tabInactiveText, '#e7e7e799');
  assert.equal(colors.cardBorder, '#cccccc33');
});

test('chromeColors prefers the theme and skips empty values', () => {
  const colors = chromeColors(
    { 'modernTab.activeBackground': '', 'list.inactiveSelectionBackground': '#112233', 'titleBar.activeBackground': '#ffffff80' },
    ThemeKind.Light,
  );
  assert.equal(colors.tabActive, '#112233');
  assert.equal(colors.bar, '#f9f9f9');
  assert.equal(colors.tabInactiveText, '#424242bf');
});

test('chromeColors uses contrast borders in high contrast themes', () => {
  const colors = chromeColors({}, ThemeKind.HighContrast);
  assert.equal(colors.tabActiveBorder, '#f38518');
  assert.equal(colors.cardBorder, '#6fc3df');
  assert.equal(colors.tabInactiveText, '#ffffff');
});

test('scopeMatches matches theme names with wildcards in any bracket', () => {
  assert.equal(scopeMatches('[Default Dark+]', 'Default Dark+'), true);
  assert.equal(scopeMatches('[Default *]', 'Default Light Modern'), true);
  assert.equal(scopeMatches('[Monokai][Solarized*]', 'Solarized Dark'), true);
  assert.equal(scopeMatches('[Monokai]', 'Monokai Dimmed'), false);
});

test('customColors lays the matching scopes over the unscoped colours', () => {
  const merged = customColors(
    { foreground: '#111111', focusBorder: '#222222', '[Monokai]': { foreground: '#333333' }, '[Other]': { focusBorder: '#444444' } },
    'Monokai',
  );
  assert.deepEqual(merged, { foreground: '#333333', focusBorder: '#222222' });
});
