interface Props {
  title: string;
  message: string;
  severity?: 'error' | 'warning';
  id?: string;
  location?: string;
  announce?: boolean;
  onClick?: () => void;
}

export function Issue({ title, message, severity = 'error', id, location, announce, onClick }: Props) {
  const className = `issue issue--${severity}`;
  const content = <>
    <span className="issue-heading">
      <strong>{title}</strong>
      {location && <span className="issue-position">{location}</span>}
    </span>
    <span>{message}</span>
  </>;

  return onClick
    ? <button type="button" className={className} onClick={onClick}>{content}</button>
    : <div className={className} id={id} role={announce ? 'alert' : undefined}>{content}</div>;
}
