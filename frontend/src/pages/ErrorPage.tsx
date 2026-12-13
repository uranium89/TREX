import { Button, Result } from 'antd';
import { useNavigate } from 'react-router-dom';

export default function ErrorPage() {
  const navigate = useNavigate();

  return (
    <Result
      status="error"
      title="An error occurred while processing your request"
      subTitle="Please retry or return to the dashboard. Detailed error information is only shown in development environments."
      extra={
        <Button type="primary" onClick={() => navigate('/dashboard')}>
          Back to dashboard
        </Button>
      }
    />
  );
}
