import type { Column } from '../../api/references'
import { displayText, formatMoment, type Change } from './values'

const eventLabels: Record<string, string> = {
  created: 'Created',
  updated: 'Updated',
  deleted: 'Deleted',
  undeleted: 'Added again',
}

/** The kind of a change, as a coloured label. */
export function EventBadge({ event }: { event: string }) {
  return <span className={`badge event-${event}`}>{eventLabels[event] ?? event}</span>
}

interface ChangeTimelineProps {
  /** The columns of the reference that the changes hold values for. */
  columns: Column[]
  /** The changes to one row, newest first. */
  changes: Change[]
  /** True when there are older changes than the ones given. */
  hasOlder: boolean
}

/**
 * The changes to one row as a list, newest first. An update shows what it changed, by
 * comparing it with the change before it.
 */
export function ChangeTimeline({ columns, changes, hasOlder }: ChangeTimelineProps) {
  return (
    <ol className="timeline">
      {changes.map((change, index) => {
        const before = changes[index + 1]
        return (
          <li key={change.id}>
            <div className="timeline-head">
              <EventBadge event={change.event} />
              <time dateTime={change.at} title={change.at}>
                {formatMoment(change.at)}
              </time>
              <span className="muted">by {change.by ?? 'someone unknown'}</span>
            </div>
            {change.comment && <p className="timeline-comment">{change.comment}</p>}
            <ChangeValues columns={columns} change={change} before={before} beforeIsKnown={before !== undefined || !hasOlder} />
          </li>
        )
      })}
    </ol>
  )
}

interface ChangeValuesProps {
  columns: Column[]
  change: Change
  /** The change before this one, when it is among the ones given. */
  before: Change | undefined
  /** False when there is a change before this one that was not given, so nothing can be compared. */
  beforeIsKnown: boolean
}

function ChangeValues({ columns, change, before, beforeIsKnown }: ChangeValuesProps) {
  if (change.event === 'deleted') {
    return <p className="muted">The row was removed.</p>
  }

  // An update is shown as what it changed, when the change before it is there to compare with.
  if (change.event === 'updated' && before && before.event !== 'deleted') {
    const differing = columns.filter((column) => change.values[column.name] !== before.values[column.name])
    if (differing.length === 0) {
      return <p className="muted">No value was changed.</p>
    }

    return (
      <dl className="values">
        {differing.map((column) => (
          <div key={column.name}>
            <dt className="mono">{column.name}</dt>
            <dd>
              <span className={`old${before.values[column.name] === null ? ' null' : ''}`}>
                {displayText(before.values[column.name])}
              </span>
              <span aria-label="changed to"> → </span>
              <span className={change.values[column.name] === null ? 'null' : undefined}>
                {displayText(change.values[column.name])}
              </span>
            </dd>
          </div>
        ))}
      </dl>
    )
  }

  // Anything else is shown as the row it left behind, without the columns that are null.
  const filled = columns.filter((column) => change.values[column.name] !== null)
  return (
    <>
      {change.event === 'updated' && !beforeIsKnown && <p className="muted">The row after this update:</p>}
      <dl className="values">
        {filled.map((column) => (
          <div key={column.name}>
            <dt className="mono">{column.name}</dt>
            <dd>{displayText(change.values[column.name])}</dd>
          </div>
        ))}
      </dl>
    </>
  )
}
