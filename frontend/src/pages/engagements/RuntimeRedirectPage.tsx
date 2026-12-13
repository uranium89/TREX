import { Navigate, useParams } from 'react-router-dom';

/** `/engagements/:id/runtime` redirects into the exploration-graph tab. */
export default function RuntimeRedirectPage() {
  const { id } = useParams();
  return (
    <Navigate to={`/engagements/${id ?? ''}?tab=exploration-graph`} replace />
  );
}
