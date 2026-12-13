/**
 * Strings are matched first so a `//` or `/*` inside one survives; comments and commas before a closing bracket go.
 * A line comment keeps its newline, and an unterminated block comment runs to the end.
 */
const noise = /("(?:\\[\s\S]|[^"\\])*")|\/\/[^\n]*|\/\*[\s\S]*?(?:\*\/|$)|,(?=\s*[}\]])/g;

/** Parses JSON with comments and trailing commas, the format VS Code theme files use. */
export function parseJsonc(text: string): unknown {
  const body = text.startsWith('\ufeff') ? text.slice(1) : text;
  return JSON.parse(body.replace(noise, (_match: string, string: string | undefined) => string ?? ''));
}
