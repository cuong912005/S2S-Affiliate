export type ExportFormat = 'xlsx' | 'pdf' | 'csv'

export const exportFormatOptions = [
  { label: 'Excel (.xlsx)', value: 'xlsx' as const },
  { label: 'PDF (.pdf)', value: 'pdf' as const },
]

export function exportFormatLabel(format?: ExportFormat) {
  return format === 'xlsx' ? 'Excel (.xlsx)' : format === 'pdf' ? 'PDF (.pdf)' : 'CSV'
}

// Giữ MIME và phần mở rộng tương ứng để trình duyệt mở tệp đúng định dạng xuất.
export function downloadExportBlob(blob: Blob, name: string, fallbackFormat: ExportFormat = 'xlsx') {
  const contentType = blob.type.split(';')[0].toLowerCase()
  const format: ExportFormat = contentType === 'application/pdf' ? 'pdf'
    : contentType === 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' ? 'xlsx'
    : contentType === 'text/csv' ? 'csv' : fallbackFormat
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  try {
    link.href = url
    link.download = `${name}.${format}`
    document.body.appendChild(link)
    link.click()
  } finally {
    link.remove()
    // Allow the browser to start reading the file before releasing its object URL.
    setTimeout(() => URL.revokeObjectURL(url), 1_000)
  }
}
