import { ChevronLeftIcon, ChevronRightIcon } from './icons'

const pageSizes = [25, 50, 100, 250]

interface PagerProps {
  /** The page shown, starting at 0. */
  page: number
  pageSize: number
  /** How many items there are over all pages. */
  total: number
  /** What the items are called, for example "rows". */
  noun: string
  onPage: (page: number) => void
  onPageSize: (pageSize: number) => void
}

/** Says which items of how many are shown, and moves between pages. */
export function Pager({ page, pageSize, total, noun, onPage, onPageSize }: PagerProps) {
  const first = total === 0 ? 0 : page * pageSize + 1
  const last = Math.min(total, (page + 1) * pageSize)
  const lastPage = Math.max(0, Math.ceil(total / pageSize) - 1)

  return (
    <div className="pager">
      <span className="pager-range">
        {total === 0 ? `No ${noun}` : `${first.toLocaleString()}–${last.toLocaleString()} of ${total.toLocaleString()} ${noun}`}
      </span>
      <label className="pager-size">
        <span>Per page</span>
        <select value={pageSize} onChange={(event) => onPageSize(Number(event.target.value))}>
          {pageSizes.map((size) => (
            <option key={size} value={size}>
              {size}
            </option>
          ))}
        </select>
      </label>
      <button
        type="button"
        className="icon-button"
        aria-label="Previous page"
        disabled={page <= 0}
        onClick={() => onPage(page - 1)}
      >
        <ChevronLeftIcon />
      </button>
      <button
        type="button"
        className="icon-button"
        aria-label="Next page"
        disabled={page >= lastPage}
        onClick={() => onPage(page + 1)}
      >
        <ChevronRightIcon />
      </button>
    </div>
  )
}
