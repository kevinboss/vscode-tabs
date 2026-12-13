export const tabCommands = ['vscodeTabs.nextTab', 'vscodeTabs.previousTab'];

export interface RequiredSetting {
  section: string;
  name: string;
  accepts(value: unknown): boolean;
  /** The value to set, given the current global value. */
  fix(value: unknown): unknown;
}

/** The VS Code settings the tab strip needs to fit into the title bar and to see its keys. */
export const requiredSettings: RequiredSetting[] = [
  { section: 'window', name: 'menuBarVisibility', accepts: (value) => value === 'compact', fix: () => 'compact' },
  { section: 'window', name: 'commandCenter', accepts: (value) => value === false, fix: () => false },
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
