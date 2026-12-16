export const tabCommands = ['vscodeTabs.nextTab', 'vscodeTabs.previousTab'];

export interface RequiredSetting {
  section: string;
  name: string;
  accepts(value: unknown): boolean;
  /** The value to set, given the current user value. */
  fix(value: unknown): unknown;
}

const commandCenter: RequiredSetting = {
  section: 'window',
  name: 'commandCenter',
  accepts: (value) => value === false,
  fix: () => false,
};

const menuBar: RequiredSetting = {
  section: 'window',
  name: 'menuBarVisibility',
  accepts: (value) => value === 'compact',
  fix: () => 'compact',
};

/** The VS Code settings the tab strip needs to fit into the title bar and to see its keys. */
export const requiredSettings: RequiredSetting[] = [
  commandCenter,
  menuBar,
  {
    section: 'window',
    name: 'title',
    accepts: (value) => typeof value === 'string' && value.includes('${rootPath}'),
    fix: () => '${dirty}${activeEditorShort}${separator}${rootPath}',
  },
  {
    section: 'terminal.integrated',
    name: 'commandsToSkipShell',
    accepts: (value) => Array.isArray(value) && tabCommands.every((command) => value.includes(command)),
    fix: (value) => {
      const current: unknown[] = Array.isArray(value) ? value : [];
      return [...current, ...tabCommands.filter((command) => !current.includes(command))];
    },
  },
];

export type ReadSetting = (setting: RequiredSetting) => unknown;

export interface SettingWrite {
  section: string;
  name: string;
  value: unknown;
  /** How long to wait before the next write. */
  waitMs?: number;
}

/** Other windows read the settings file with a delay and would skip a value that is replaced sooner. */
const otherWindowsMs = 1000;

export const missingSettings = (read: ReadSetting): RequiredSetting[] =>
  requiredSettings.filter((setting) => !setting.accepts(read(setting)));

/**
 * The writes that put the missing settings in place, in order.
 * Turning off the command center leaves the Command Palette on top of the title bar, under the tabs, until VS Code lays out the window again.
 * Removing the menu bar from the title bar causes that layout, so it always comes after the command center.
 */
export function settingWrites(read: ReadSetting): SettingWrite[] {
  const missing = missingSettings(read);
  const write = (setting: RequiredSetting, value: unknown): SettingWrite => ({ section: setting.section, name: setting.name, value });
  const writes = missing.map((setting) => write(setting, setting.fix(read(setting))));
  return missing.includes(commandCenter) && !missing.includes(menuBar)
    ? [{ ...write(menuBar, 'classic'), waitMs: otherWindowsMs }, write(commandCenter, false), write(menuBar, 'compact'), ...writes.slice(1)]
    : writes;
}
