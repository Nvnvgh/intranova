import { Link, type LinkProps } from 'react-router-dom';

export function UnstyledLink({ style, ...props }: LinkProps) {
  return (
    <Link
      style={{ color: 'inherit', textDecoration: 'none', ...style }}
      {...props}
    />
  );
}
