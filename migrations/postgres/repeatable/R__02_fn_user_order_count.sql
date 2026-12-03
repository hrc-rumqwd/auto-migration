-- R__02: Repeatable function to count user orders
CREATE OR REPLACE FUNCTION fn_get_user_order_count(p_user_id BIGINT)
RETURNS INTEGER
LANGUAGE SQL
AS $$
    SELECT COUNT(*)::INTEGER
    FROM orders
    WHERE user_id = p_user_id;
$$;
