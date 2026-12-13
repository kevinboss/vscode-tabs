/** The values of `vscode.ColorThemeKind`, so the theme logic stays usable without the `vscode` module. */
export const ThemeKind = { Light: 1, Dark: 2, HighContrast: 3, HighContrastLight: 4 } as const;

export type ThemeKind = (typeof ThemeKind)[keyof typeof ThemeKind];

export const isHighContrast = (kind: ThemeKind): boolean =>
  kind === ThemeKind.HighContrast || kind === ThemeKind.HighContrastLight;
