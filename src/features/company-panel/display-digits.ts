// Presentation only: preserve identifiers, leading zeroes, and API values.
export function persianDisplayDigits(value: string): string {
  return value.replace(/[0-9\u0660-\u0669]/g, digit => {
    const code = digit.charCodeAt(0);
    return String.fromCharCode(0x06f0 + (code >= 0x0660 ? code - 0x0660 : code - 48));
  });
}
