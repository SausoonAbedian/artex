export const Alert = ({ children }: { children?: string }) => (
  <p role="alert" className="text-red-700 empty:hidden">
    {children}
  </p>
);
