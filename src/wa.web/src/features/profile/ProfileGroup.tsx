import type { ReactNode } from 'react'

interface ProfileGroupProps {
  id: string            // section id; the title id is `${id}-title`
  title: string
  description: string
  className?: string    // extra hook class (pf-notify, pf-export, …)
  intro?: ReactNode     // extra content under the description (preview, lock)
  children: ReactNode   // the group's fields
}

/** US-067-02 (AC-067-2.1): one profile group — title and description on the left, fields on the right from 900 px. */
export function ProfileGroup({ id, title, description, className, intro, children }: ProfileGroupProps) {
  const titleId = `${id}-title`
  return (
    <section id={id} className={className ? `pf-group ${className}` : 'pf-group'} aria-labelledby={titleId}>
      <div className="pf-group-intro">
        <h2 id={titleId} className="pf-group-title">{title}</h2>
        <p className="pf-group-body">{description}</p>
        {intro}
      </div>
      <div className="pf-group-fields">{children}</div>
    </section>
  )
}

export default ProfileGroup
