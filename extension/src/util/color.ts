type Channels = readonly [red: number, green: number, blue: number, alpha: number];

const hexColor = /^[0-9a-f]{6}([0-9a-f]{2})?$/i;

/** The hex digits of a colour, with the short forms `#rgb` and `#rgba` doubled out to six or eight. */
function hexDigits(value: string): string {
  const hex = value.replace('#', '');
  return hex.length <= 4 ? hex.replace(/./g, (digit) => digit + digit) : hex;
}

function channels(value: string): Channels | undefined {
  const hex = hexDigits(value);
  if (!hexColor.test(hex)) {
    return undefined;
  }
  const at = (index: number): number => (index < hex.length ? parseInt(hex.slice(index, index + 2), 16) : 255);
  return [at(0), at(2), at(4), at(6)];
}

const byte = (value: number): string => Math.round(value).toString(16).padStart(2, '0');

/** Blends a colour that may carry alpha over an opaque base, giving `#rrggbb`, or '' when either is not a hex colour. */
export function opaque(color: string, base: string): string {
  const top = channels(color);
  const under = channels(base);
  if (!top || !under) {
    return '';
  }
  const [red, green, blue, alpha] = top;
  const [baseRed, baseGreen, baseBlue] = under;
  const mix = (over: number, below: number): string => byte(below + ((over - below) * alpha) / 255);
  return `#${mix(red, baseRed)}${mix(green, baseGreen)}${mix(blue, baseBlue)}`;
}

/** Scales a hex colour's alpha by `alpha`, giving `#rrggbbaa`, or '' when it is not a hex colour. */
export function withAlpha(color: string, alpha: number): string {
  const hex = hexDigits(color);
  if (!hexColor.test(hex)) {
    return '';
  }
  const own = hex.length === 8 ? parseInt(hex.slice(6), 16) / 255 : 1;
  return `#${hex.slice(0, 6)}${byte(own * alpha * 255)}`;
}
