/** The hex digits of a colour, with the short forms `#rgb` and `#rgba` doubled out to six or eight. */
function hexDigits(value: string): string {
  const hex = value.replace('#', '');
  return hex.length <= 4 ? hex.replace(/./g, (digit) => digit + digit) : hex;
}

function channels(value: string): number[] | undefined {
  const hex = hexDigits(value);
  return /^[0-9a-f]{6}([0-9a-f]{2})?$/i.test(hex)
    ? [0, 2, 4, 6].map((at) => (at < hex.length ? parseInt(hex.slice(at, at + 2), 16) : 255))
    : undefined;
}

/** Blends a colour that may carry alpha over an opaque base, giving `#rrggbb`, or '' when either is not a hex colour. */
export function opaque(color: string, base: string): string {
  const top = channels(color);
  const under = channels(base);
  if (!top || !under) {
    return '';
  }
  const alpha = top[3]! / 255;
  return `#${[0, 1, 2]
    .map((i) => Math.round(under[i]! + (top[i]! - under[i]!) * alpha).toString(16).padStart(2, '0'))
    .join('')}`;
}

/** Scales a hex colour's alpha by `alpha`, giving `#rrggbbaa`, or '' when it is not a hex colour. */
export function withAlpha(color: string, alpha: number): string {
  const hex = hexDigits(color);
  if (!/^[0-9a-f]{6}([0-9a-f]{2})?$/i.test(hex)) {
    return '';
  }
  const own = hex.length === 8 ? parseInt(hex.slice(6), 16) / 255 : 1;
  return `#${hex.slice(0, 6)}${Math.round(own * alpha * 255).toString(16).padStart(2, '0')}`;
}
