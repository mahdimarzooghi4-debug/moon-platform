export type CsvColumn<T> = {
  label: string;
  value: (item: T) => string | number | null | undefined;
};

function escapeCell(value: string | number | null | undefined) {
  const raw = value == null ? "" : String(value);
  const text = typeof value === "string" && /^(?:[\s\uFEFF]*[=+\-@]|[\t\r\n])/.test(raw) ? "'"+raw : raw;
  return `"${text.replace(/"/g, '""')}"`;
}

export function downloadCsv<T>(filename: string, columns: CsvColumn<T>[], rows: T[]) {
  const header = columns.map((column) => escapeCell(column.label)).join(",");
  const body = rows.map((row) => columns.map((column) => escapeCell(column.value(row))).join(","));
  const csv = `\uFEFF${[header, ...body].join("\r\n")}`;
  const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = filename.endsWith(".csv") ? filename : `${filename}.csv`;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
