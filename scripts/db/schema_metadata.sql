SELECT json_build_object(
 'columns', (SELECT json_agg(json_build_object('t',c.relname,'c',a.attname,'type',format_type(a.atttypid,a.atttypmod),'nn',a.attnotnull,'n',a.attnum) ORDER BY c.relname,a.attnum)
   FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace ns ON ns.oid=c.relnamespace
   WHERE ns.nspname='public' AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped),
 'pks', (SELECT json_agg(json_build_object('t',c.relname,'c',a.attname))
   FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=ANY(k.conkey)
   WHERE k.contype='p' AND k.connamespace='public'::regnamespace),
 'fks', (SELECT json_agg(json_build_object('t',c.relname,'c',a.attname,'p',p.relname,'del',k.confdeltype::text) ORDER BY c.relname,a.attname)
   FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_class p ON p.oid=k.confrelid JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=k.conkey[1]
   WHERE k.contype='f' AND k.connamespace='public'::regnamespace),
 'checks', (SELECT count(*) FROM pg_constraint WHERE contype='c' AND connamespace='public'::regnamespace),
 'excl', (SELECT json_agg(c.relname||'.'||k.conname) FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid WHERE k.contype='x' AND k.connamespace='public'::regnamespace)
);
