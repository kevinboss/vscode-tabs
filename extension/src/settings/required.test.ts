import assert from 'node:assert/strict';
import { test } from 'node:test';
import { missingSettings, requiredSettings, settingWrites, tabCommands, type ReadSetting, type RequiredSetting } from './required';

const setting = (name: string): RequiredSetting => {
  const found = requiredSettings.find((candidate) => candidate.name === name);
  assert.ok(found);
  return found;
};

test('the window settings accept only the values the tab strip needs', () => {
  assert.equal(setting('menuBarVisibility').accepts('compact'), true);
  assert.equal(setting('menuBarVisibility').accepts('classic'), false);
  assert.equal(setting('commandCenter').accepts(false), true);
  assert.equal(setting('commandCenter').accepts(undefined), false);
  assert.equal(setting('title').accepts('${activeEditorShort} - ${rootPath}'), true);
  assert.equal(setting('title').accepts('${activeEditorShort}'), false);
});

test('commandsToSkipShell needs both tab commands', () => {
  const skip = setting('commandsToSkipShell');
  assert.equal(skip.accepts([...tabCommands, 'other']), true);
  assert.equal(skip.accepts(['vscodeTabs.nextTab']), false);
  assert.equal(skip.accepts(undefined), false);
});

test('commandsToSkipShell adds only the missing commands to the user list', () => {
  const skip = setting('commandsToSkipShell');
  assert.deepEqual(skip.fix(['other', 'vscodeTabs.nextTab']), ['other', 'vscodeTabs.nextTab', 'vscodeTabs.previousTab']);
  assert.deepEqual(skip.fix(undefined), tabCommands);
});

const reader =
  (values: Record<string, unknown>): ReadSetting =>
  (candidate) =>
    values[candidate.name];

const inPlace = {
  commandCenter: false,
  menuBarVisibility: 'compact',
  title: '${rootPath}',
  commandsToSkipShell: tabCommands,
};

const order = (values: Record<string, unknown>): [string, unknown][] => settingWrites(reader(values)).map(({ name, value }) => [name, value]);

test('nothing is missing or written once every setting is in place', () => {
  assert.deepEqual(missingSettings(reader(inPlace)), []);
  assert.deepEqual(order(inPlace), []);
});

test('the menu bar leaves the title bar after the command center', () => {
  assert.deepEqual(
    order({ commandCenter: true, menuBarVisibility: 'classic' }).map(([name]) => name),
    ['commandCenter', 'menuBarVisibility', 'title', 'commandsToSkipShell'],
  );
});

test('a menu bar that is already compact comes back until the command center is gone', () => {
  assert.deepEqual(order({ ...inPlace, commandCenter: true }), [
    ['menuBarVisibility', 'classic'],
    ['commandCenter', false],
    ['menuBarVisibility', 'compact'],
  ]);
  assert.ok(settingWrites(reader({ ...inPlace, commandCenter: true }))[0]?.waitMs);
});

test('the command center stays untouched when it is already off', () => {
  assert.deepEqual(order({ ...inPlace, menuBarVisibility: 'classic' }), [['menuBarVisibility', 'compact']]);
});
